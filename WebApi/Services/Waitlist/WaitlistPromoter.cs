using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using WebApi.Services.Enrollments;

namespace WebApi.Services.Waitlist;

public sealed class WaitlistPromoter
{
    private readonly IUnitOfWork _unitOfWork;

    public WaitlistPromoter(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    // решение: операция, освобождающая места, блокирует абонемент своего клиента вместе с абонементами
    // ожидающих, одним запросом в порядке user_id, ещё до изменения своего абонемента. Иначе две
    // отмены на разных занятиях, где клиенты ждут друг у друга, брали бы абонементы в разном порядке.
    public async Task LockPassesAsync(long classId, long releasingUserId, CancellationToken ct)
    {
        var waiting = await _unitOfWork.Waitlist.GetWaitingForUpdateAsync(classId, ct);

        await _unitOfWork.Pass.GetByUsersForUpdateAsync(waiting.Select(x => x.UserId).Append(releasingUserId), ct);
    }

    public async Task<IReadOnlyList<Enrollment>> PromoteAsync(
        Class scheduledClass,
        DateTime now,
        CancellationToken ct)
    {
        var waiting = await _unitOfWork.Waitlist.GetWaitingForUpdateAsync(scheduledClass.Id, ct);

        if (waiting.Count == 0)
        {
            return [];
        }

        var bookedSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id, ct);
        var freeSeats = scheduledClass.Capacity - bookedSeats;

        if (freeSeats <= 0)
        {
            return [];
        }

        var passes = (await _unitOfWork.Pass.GetByUsersForUpdateAsync(waiting.Select(x => x.UserId), ct))
            .ToDictionary(x => x.UserId);
        var today = DateOnly.FromDateTime(now);
        var promoted = new List<Enrollment>();

        foreach (var entry in waiting)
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
            if (!passes.TryGetValue(entry.UserId, out var pass)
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
