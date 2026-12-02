using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using WebApi.Services.Enrollments;

namespace WebApi.Services.Waitlist;

public sealed record LockedWaitlist(int FreeSeats, IReadOnlyList<WaitlistEntry> Entries, IReadOnlyDictionary<long, Pass> Passes);

public sealed class WaitlistPromoter
{
    private readonly IUnitOfWork _unitOfWork;

    public WaitlistPromoter(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<LockedWaitlist> LockAsync(
        Class scheduledClass, long releasingUserId, int releasedSeats, int refund, DateOnly today, CancellationToken ct)
    {
        var booked = await _unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id, ct);
        var freeSeats = scheduledClass.Capacity - (booked - releasedSeats);
        var remaining = freeSeats;
        var selected = new List<WaitlistEntry>();

        // решение: строка занятия фиксирует очередь. Читаем её до заполнения мест с учётом
        // предстоящего возврата, затем блокируем выбранные абонементы и абонемент владельца по user_id.
        var candidates = _unitOfWork.Waitlist.GetPayableInQueueOrder(scheduledClass.Id, freeSeats, today, releasingUserId, refund);
        await foreach (var entry in candidates.WithCancellation(ct))
        {
            if (entry.Seats > remaining)
            {
                continue;
            }

            selected.Add(entry);
            remaining -= entry.Seats;
            if (remaining == 0)
            {
                break;
            }
        }

        var transaction = _unitOfWork.DbContext.Database.CurrentTransaction!;
        const string savepoint = "before_waitlist_passes";
        if (selected.Count > 0)
        {
            await transaction.CreateSavepointAsync(savepoint, ct);
        }

        var passes = await LockPassesAsync(selected, releasingUserId, ct);
        if (selected.Count > 0)
        {
            if (selected.Any(entry => !passes.TryGetValue(entry.UserId, out var pass)
                || pass.ValidUntil < today
                || (long)pass.RemainingVisits + (entry.UserId == releasingUserId ? refund : 0) < entry.Seats))
            {
                // решение: если баланс изменился, освобождаем пробные блокировки и берём полный набор
                // в едином порядке. Повторный выбор под блокировками обойдётся без новых попыток.
                await transaction.RollbackToSavepointAsync(savepoint, ct);
                foreach (var pass in passes.Values)
                {
                    _unitOfWork.DbContext.Entry(pass).State = EntityState.Detached;
                }

                selected = await _unitOfWork.Waitlist.GetWaitingForUpdateAsync(scheduledClass.Id, ct);
                passes = await LockPassesAsync(selected, releasingUserId, ct);
            }

            await transaction.ReleaseSavepointAsync(savepoint, ct);
        }

        return new LockedWaitlist(freeSeats, selected, passes);
    }

    private async Task<Dictionary<long, Pass>> LockPassesAsync(IEnumerable<WaitlistEntry> entries, long ownerId, CancellationToken ct)
    {
        var passes = await _unitOfWork.Pass.GetByUsersForUpdateAsync(entries.Select(entry => entry.UserId).Append(ownerId), ct);
        return passes.ToDictionary(pass => pass.UserId);
    }

    public async Task<IReadOnlyList<Enrollment>> PromoteAsync(
        Class scheduledClass,
        LockedWaitlist queue,
        DateTime now,
        CancellationToken ct)
    {
        if (queue.Entries.Count == 0)
        {
            return [];
        }

        var freeSeats = queue.FreeSeats;

        if (freeSeats <= 0)
        {
            return [];
        }

        var today = DateOnly.FromDateTime(now);
        var promoted = new List<Enrollment>();

        foreach (var entry in queue.Entries)
        {
            if (freeSeats <= 0)
            {
                break;
            }

            // решение: места раздаются по очереди, но тот, кому не хватает освободившихся мест,
            // не держит остальных: место отдаётся следующему, кому хватает. Иначе это место
            // тут же займёт обычной записью тот, кто в очереди не стоял. Цена — большая группа
            // может долго уступать одиночкам; это отмечено в описании решения.
            if (entry.Seats > freeSeats)
            {
                continue;
            }

            // решение: если абонемент ожидающего просрочен или посещений не хватает, его
            // пропускаем, но из очереди не убираем: продлит абонемент — получит следующее место.
            if (!queue.Passes.TryGetValue(entry.UserId, out var pass)
                || BookingRules.CheckPassCanPay(pass, entry.Seats, today) is not null)
            {
                continue;
            }

            var enrollment = new Enrollment
            {
                UserId = entry.UserId,
                ClassId = scheduledClass.Id,
                Seats = entry.Seats,
                Status = EnrollmentStatuses.Active,
                CreatedAt = now
            };

            await _unitOfWork.Enrollment.CreateAsync(enrollment, ct);

            pass.RemainingVisits -= entry.Seats;
            entry.Status = WaitlistStatuses.Promoted;
            entry.ResolvedAt = now;
            entry.Enrollment = enrollment;
            freeSeats -= entry.Seats;

            promoted.Add(enrollment);
        }

        if (promoted.Count > 0)
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }

        return promoted;
    }
}
