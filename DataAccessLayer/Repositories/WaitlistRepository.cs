using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class WaitlistRepository : GenericRepository<WaitlistEntry>, IWaitlistRepository
{
    public WaitlistRepository(DbSet<WaitlistEntry> dbSet)
        : base(dbSet)
    {
    }

    public async Task<WaitlistEntry?> FindReadOnlyAsync(long id, CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    public async Task<WaitlistEntry?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        var entries = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM waitlist_entries WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(ct);

        return entries.SingleOrDefault();
    }

    // решение: порядок очереди — по id, а не по created_at. Записи на одно занятие создаются под
    // блокировкой его строки, поэтому id растёт строго в порядке прихода, а created_at берётся из
    // часов экземпляра приложения и при нескольких экземплярах может перемешать очередь.
    public async Task<List<WaitlistEntry>> GetWaitingForUpdateAsync(long classId, CancellationToken ct = default)
    {
        return await _dbSet
            .FromSqlInterpolated($"""
                SELECT * FROM waitlist_entries
                WHERE class_id = {classId} AND status = 'waiting'
                ORDER BY id
                FOR NO KEY UPDATE
                """)
            .ToListAsync(ct);
    }

    public IAsyncEnumerable<WaitlistEntry> GetPayableInQueueOrder(long classId, int freeSeats, DateOnly today, long refundUserId, int refund)
    {
        var passes = _dbSet.GetContext().Set<Pass>();
        var candidates = from entry in _dbSet
                         join pass in passes on entry.UserId equals pass.UserId
                         where entry.ClassId == classId && entry.Status == WaitlistStatuses.Waiting
                             && entry.Seats <= freeSeats && pass.ValidUntil >= today
                             && (long)pass.RemainingVisits + (entry.UserId == refundUserId ? refund : 0) >= entry.Seats
                         orderby entry.Id
                         select entry;

        return candidates.AsAsyncEnumerable();
    }

    public async Task<bool> IsWaitingAsync(long userId, long classId, CancellationToken ct = default)
    {
        return await _dbSet.AnyAsync(
            x => x.UserId == userId && x.ClassId == classId && x.Status == WaitlistStatuses.Waiting,
            ct);
    }

    public async Task<int> GetPositionAsync(WaitlistEntry entry, CancellationToken ct = default)
    {
        return await _dbSet.CountAsync(
            x => x.ClassId == entry.ClassId
                && x.Status == WaitlistStatuses.Waiting
                && x.Id <= entry.Id,
            ct);
    }
}
