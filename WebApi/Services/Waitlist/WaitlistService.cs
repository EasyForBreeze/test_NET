using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using WebApi.Contracts.Waitlist;
using WebApi.Services.Enrollments;
using WebApi.Services.Idempotency;

namespace WebApi.Services.Waitlist;

public sealed class WaitlistService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TransactionRunner _transactions;
    private readonly IdempotencyGuard _idempotency;
    private readonly ClubClock _clock;

    public WaitlistService(
        IUnitOfWork unitOfWork,
        TransactionRunner transactions,
        IdempotencyGuard idempotency,
        ClubClock clock)
    {
        _unitOfWork = unitOfWork;
        _transactions = transactions;
        _idempotency = idempotency;
        _clock = clock;
    }

    public async Task<ServiceResult<WaitlistEntryResponse>> JoinAsync(
        long userId,
        string idempotencyKey,
        JoinWaitlistRequest request,
        CancellationToken ct)
    {
        var idempotencyRequest = new IdempotencyRequest(
            userId,
            IdempotencyScopes.Waitlist,
            idempotencyKey,
            $"{request.ClassId}:{request.Seats}");

        return await _transactions.RunAsync<ServiceResult<WaitlistEntryResponse>>(async token =>
        {
            var check = await _idempotency.BeginAsync<WaitlistEntryResponse>(idempotencyRequest, token);

            if (check.IsMismatch)
            {
                return ServiceError.Conflict(ConflictReasons.IdempotencyKeyReused);
            }

            if (check.IsReplay)
            {
                return ServiceResult<WaitlistEntryResponse>.Success(check.Response!);
            }

            var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(request.ClassId, token);

            if (scheduledClass is null)
            {
                return ServiceError.NotFound;
            }

            var now = _clock.UtcNow;

            if (BookingRules.CheckClassOpen(scheduledClass, now) is { } classError)
            {
                return classError;
            }

            if (await _unitOfWork.Waitlist.IsWaitingAsync(userId, scheduledClass.Id, token))
            {
                return ServiceError.Conflict(ConflictReasons.AlreadyWaiting);
            }

            var bookedSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id, token);

            if (BookingRules.FitsCapacity(scheduledClass, bookedSeats, request.Seats))
            {
                return ServiceError.Conflict(ConflictReasons.SeatsAvailable);
            }

            // решение: собственная причина проверяется только после всех причин контракта, чтобы не
            // подменять их. Заявку больше вместимости не исполнить никогда, поэтому её отклоняем
            // сразу причиной seats-exceed-capacity, а не держим в очереди вечно.
            if (request.Seats > scheduledClass.Capacity)
            {
                return ServiceError.Conflict(ConflictReasons.SeatsExceedCapacity);
            }

            // решение: абонемент при постановке в очередь не проверяется: в контракте очереди таких
            // причин нет, а к моменту продвижения абонемент могут продлить. Оплата проверяется при
            // продвижении — так же, как для тех, кто уже ждёт. Посещения заранее не резервируются.
            var entry = new WaitlistEntry
            {
                UserId = userId,
                ClassId = scheduledClass.Id,
                Seats = request.Seats,
                Status = WaitlistStatuses.Waiting,
                CreatedAt = now
            };

            await _unitOfWork.Waitlist.CreateAsync(entry, token);
            await _unitOfWork.SaveChangesAsync(token);

            var response = new WaitlistEntryResponse
            {
                Id = entry.Id,
                ClassId = entry.ClassId,
                Seats = entry.Seats,
                Position = await _unitOfWork.Waitlist.GetPositionAsync(entry, token),
                CreatedAt = entry.CreatedAt
            };

            await _idempotency.RememberAsync(idempotencyRequest, response, token);
            await _unitOfWork.SaveChangesAsync(token);

            return ServiceResult<WaitlistEntryResponse>.Success(response);
        }, ct);
    }

    public async Task<ServiceResult<LeaveWaitlistResponse>> LeaveAsync(
        long userId,
        long entryId,
        CancellationToken ct)
    {
        var existing = await _unitOfWork.Waitlist.FindReadOnlyAsync(entryId, ct);

        if (existing is null || existing.UserId != userId)
        {
            return ServiceError.NotFound;
        }

        if (CheckLeavable(existing) is { } settled)
        {
            return settled;
        }

        return await _transactions.RunAsync<ServiceResult<LeaveWaitlistResponse>>(async token =>
        {
            await _unitOfWork.Class.GetForUpdateAsync(existing.ClassId, token);
            var entry = await _unitOfWork.Waitlist.GetForUpdateAsync(entryId, token);

            if (entry is null)
            {
                return ServiceError.NotFound;
            }

            if (CheckLeavable(entry) is { } current)
            {
                return current;
            }

            entry.Status = WaitlistStatuses.Cancelled;
            entry.ResolvedAt = _clock.UtcNow;
            await _unitOfWork.SaveChangesAsync(token);

            return ServiceResult<LeaveWaitlistResponse>.Success(Cancelled(entry.Id));
        }, ct);
    }

    private static ServiceResult<LeaveWaitlistResponse>? CheckLeavable(WaitlistEntry entry)
    {
        return entry.Status switch
        {
            WaitlistStatuses.Cancelled => ServiceResult<LeaveWaitlistResponse>.Success(Cancelled(entry.Id)),
            // решение: запись, уже превращённая в бронь, «отменённой» не становится — ответ
            // cancelled был бы неправдой. Отвечаем 409 waitlist-promoted: отменять нужно бронь.
            WaitlistStatuses.Promoted => ServiceError.Conflict(ConflictReasons.WaitlistPromoted),
            _ => null
        };
    }

    private static LeaveWaitlistResponse Cancelled(long id)
    {
        return new LeaveWaitlistResponse
        {
            Id = id,
            Status = WaitlistStatuses.Cancelled
        };
    }
}
