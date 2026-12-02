using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using WebApi.Contracts.Enrollments;
using WebApi.Services.Idempotency;
using WebApi.Services.Waitlist;

namespace WebApi.Services.Enrollments;

public sealed class EnrollmentService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TransactionRunner _transactions;
    private readonly IdempotencyGuard _idempotency;
    private readonly WaitlistPromoter _promoter;
    private readonly EnrollmentCardService _cards;
    private readonly ClubClock _clock;

    public EnrollmentService(
        IUnitOfWork unitOfWork,
        TransactionRunner transactions,
        IdempotencyGuard idempotency,
        WaitlistPromoter promoter,
        EnrollmentCardService cards,
        ClubClock clock)
    {
        _unitOfWork = unitOfWork;
        _transactions = transactions;
        _idempotency = idempotency;
        _promoter = promoter;
        _cards = cards;
        _clock = clock;
    }

    public async Task<ServiceResult<EnrollmentResponse>> CreateAsync(
        long userId,
        string idempotencyKey,
        CreateEnrollmentRequest request,
        CancellationToken ct)
    {
        var idempotencyRequest = new IdempotencyRequest(
            userId,
            IdempotencyScopes.Enrollment,
            idempotencyKey,
            $"{request.ClassId}:{request.Seats}");

        return await _transactions.RunAsync<ServiceResult<EnrollmentResponse>>(async token =>
        {
            var check = await _idempotency.BeginAsync<EnrollmentResponse>(idempotencyRequest, token);

            if (check.IsMismatch)
            {
                return ServiceError.Conflict(ConflictReasons.IdempotencyKeyReused);
            }

            if (check.IsReplay)
            {
                return ServiceResult<EnrollmentResponse>.Success(check.Response!);
            }

            var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(request.ClassId, token);

            if (scheduledClass is null)
            {
                return ServiceError.NotFound;
            }

            var now = _clock.UtcNow;
            var today = DateOnly.FromDateTime(now);

            if (BookingRules.CheckClassOpen(scheduledClass, now) is { } classError)
            {
                return classError;
            }

            var pass = await GetPassForUpdateAsync(userId, token);

            if (BookingRules.CheckPassCanPay(pass, request.Seats, today) is { } passError)
            {
                return passError;
            }

            var bookedSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id, token);

            if (!BookingRules.FitsCapacity(scheduledClass, bookedSeats, request.Seats))
            {
                return ServiceError.Conflict(ConflictReasons.CapacityExceeded);
            }

            var enrollment = new Enrollment
            {
                UserId = userId,
                ClassId = scheduledClass.Id,
                Seats = request.Seats,
                Status = EnrollmentStatuses.Active,
                CreatedAt = now
            };

            await _unitOfWork.Enrollment.CreateAsync(enrollment, token);
            pass.RemainingVisits -= request.Seats;
            await _unitOfWork.SaveChangesAsync(token);

            var response = new EnrollmentResponse
            {
                Id = enrollment.Id,
                ClassId = enrollment.ClassId,
                Seats = enrollment.Seats,
                Status = enrollment.Status,
                CreatedAt = enrollment.CreatedAt
            };

            await _idempotency.RememberAsync(idempotencyRequest, response, token);
            await _unitOfWork.SaveChangesAsync(token);

            return ServiceResult<EnrollmentResponse>.Success(response);
        }, ct);
    }

    public async Task<ServiceResult<EnrollmentCardResponse>> ChangeSeatsAsync(
        long userId,
        long enrollmentId,
        int seats,
        CancellationToken ct)
    {
        var existing = await _unitOfWork.Enrollment.FindReadOnlyAsync(enrollmentId, ct);

        if (existing is null || existing.UserId != userId)
        {
            return ServiceError.NotFound;
        }

        return await _transactions.RunAsync<ServiceResult<EnrollmentCardResponse>>(async token =>
        {
            var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(existing.ClassId, token);
            var enrollment = await _unitOfWork.Enrollment.GetForUpdateAsync(enrollmentId, token);

            if (scheduledClass is null || enrollment is null)
            {
                return ServiceError.NotFound;
            }

            if (enrollment.Status == EnrollmentStatuses.Cancelled)
            {
                return ServiceError.Conflict(ConflictReasons.EnrollmentCancelled);
            }

            var now = _clock.UtcNow;
            var today = DateOnly.FromDateTime(now);

            if (BookingRules.CheckClassOpen(scheduledClass, now) is { } classError)
            {
                return classError;
            }

            var delta = seats - enrollment.Seats;

            if (delta == 0)
            {
                return await _cards.GetAsync(userId, enrollmentId, token);
            }

            var queue = delta < 0
                ? await _promoter.LockAsync(scheduledClass, userId, -delta, -delta, today, token)
                : null;
            var pass = queue is null ? await GetPassForUpdateAsync(userId, token) : queue.Passes[userId];

            if (delta > 0)
            {
                if (BookingRules.CheckPassCanPay(pass, delta, today) is { } passError)
                {
                    return passError;
                }

                var bookedSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id, token);

                if (!BookingRules.FitsCapacity(scheduledClass, bookedSeats, delta))
                {
                    return ServiceError.Conflict(ConflictReasons.CapacityExceeded);
                }
            }

            pass.RemainingVisits -= delta;
            enrollment.Seats = seats;
            await _unitOfWork.SaveChangesAsync(token);

            // решение: уменьшение брони освобождает места так же, как отмена, поэтому они тоже
            // уходят ожидающим — иначе их заберёт обычная запись в обход очереди.
            if (queue is not null)
            {
                await _promoter.PromoteAsync(scheduledClass, queue, now, token);
            }

            return await _cards.GetAsync(userId, enrollmentId, token);
        }, ct);
    }

    public async Task<ServiceResult<CancelEnrollmentResponse>> CancelAsync(
        long userId,
        long enrollmentId,
        CancellationToken ct)
    {
        var existing = await _unitOfWork.Enrollment.FindReadOnlyAsync(enrollmentId, ct);

        if (existing is null || existing.UserId != userId)
        {
            return ServiceError.NotFound;
        }

        if (existing.Status == EnrollmentStatuses.Cancelled)
        {
            return ServiceResult<CancelEnrollmentResponse>.Success(ToCancelResponse(existing));
        }

        return await _transactions.RunAsync<ServiceResult<CancelEnrollmentResponse>>(async token =>
        {
            var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(existing.ClassId, token);
            var enrollment = await _unitOfWork.Enrollment.GetForUpdateAsync(enrollmentId, token);

            if (scheduledClass is null || enrollment is null)
            {
                return ServiceError.NotFound;
            }

            if (enrollment.Status == EnrollmentStatuses.Cancelled)
            {
                return ServiceResult<CancelEnrollmentResponse>.Success(ToCancelResponse(enrollment));
            }

            var now = _clock.UtcNow;

            if (!scheduledClass.IsCancelled && BookingRules.HasStarted(scheduledClass, now))
            {
                return ServiceError.Conflict(ConflictReasons.ClassStarted);
            }

            var refund = BookingRules.RefundOnCancel(scheduledClass, enrollment, now);

            var queue = scheduledClass.IsCancelled ? null
                : await _promoter.LockAsync(scheduledClass, userId, enrollment.Seats, refund, DateOnly.FromDateTime(now), token);

            if (refund > 0)
            {
                var pass = queue is null ? await GetPassForUpdateAsync(userId, token) : queue.Passes[userId];
                pass.RemainingVisits += refund;
            }

            enrollment.Status = EnrollmentStatuses.Cancelled;
            enrollment.CancelledAt = now;
            enrollment.RefundedVisits = refund;
            await _unitOfWork.SaveChangesAsync(token);

            if (queue is not null)
            {
                await _promoter.PromoteAsync(scheduledClass, queue, now, token);
            }

            return ServiceResult<CancelEnrollmentResponse>.Success(ToCancelResponse(enrollment));
        }, ct);
    }

    private async Task<Pass> GetPassForUpdateAsync(long userId, CancellationToken ct)
    {
        return await _unitOfWork.Pass.GetByUserForUpdateAsync(userId, ct)
            ?? throw new InvalidOperationException($"User {userId} has no pass.");
    }

    private static CancelEnrollmentResponse ToCancelResponse(Enrollment enrollment)
    {
        return new CancelEnrollmentResponse
        {
            Id = enrollment.Id,
            Status = EnrollmentStatuses.Cancelled,
            RefundedVisits = enrollment.RefundedVisits ?? throw new InvalidOperationException("Cancelled enrollment has no refund amount.")
        };
    }
}
