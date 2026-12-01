using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using DataAccessLayer.Models;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class EnrollmentRepository : GenericRepository<Enrollment>, IEnrollmentRepository
{
    public EnrollmentRepository(DbSet<Enrollment> dbSet)
        : base(dbSet)
    {
    }

    public async Task<List<Enrollment>> GetByUserAsync(long userId, CancellationToken ct = default)
    {
        return await _dbSet
            .Where(x => x.UserId == userId)
            .ToListAsync(ct);
    }

    public async Task<Enrollment?> FindReadOnlyAsync(long id, CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    // решение: карточка собирается одним запросом. Фильтр отменённых занятий снят: бронь на
    // отменённое клубом занятие карточка отдавать обязана. Абонемент у клиента ровно один, это
    // закреплено уникальным индексом, поэтому соединение по user_id даёт одну строку.
    public async Task<EnrollmentCardRow?> GetCardAsync(long id, long userId, CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.Id == id && x.UserId == userId)
            .Join(
                _dbSet.GetContext().Set<Pass>(),
                enrollment => enrollment.UserId,
                pass => pass.UserId,
                (enrollment, pass) => new EnrollmentCardRow
                {
                    Id = enrollment.Id,
                    Status = enrollment.Status,
                    Seats = enrollment.Seats,
                    CreatedAt = enrollment.CreatedAt,
                    ClassId = enrollment.ClassId,
                    ClassTitle = enrollment.Class.Title,
                    ClassStartsAt = enrollment.Class.StartsAt,
                    ClassDurationMinutes = enrollment.Class.DurationMinutes,
                    ClassIsCancelled = enrollment.Class.IsCancelled,
                    RoomId = enrollment.Class.RoomId,
                    RoomName = enrollment.Class.Room.Name,
                    PassRemainingVisits = pass.RemainingVisits,
                    PassValidUntil = pass.ValidUntil
                })
            .FirstOrDefaultAsync(ct);
    }

    public async Task<Enrollment?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        var enrollments = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM enrollments WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(ct);

        return enrollments.SingleOrDefault();
    }

    public async Task<int> GetActiveSeatsAsync(long classId, CancellationToken ct = default)
    {
        return await _dbSet
            .Where(x => x.ClassId == classId && x.Status == EnrollmentStatuses.Active)
            .SumAsync(x => x.Seats, ct);
    }
}
