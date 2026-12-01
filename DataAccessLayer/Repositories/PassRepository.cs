using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class PassRepository : GenericRepository<Pass>, IPassRepository
{
    public PassRepository(DbSet<Pass> dbSet)
        : base(dbSet)
    {
    }

    public async Task<Pass?> GetByUserAsync(long userId, CancellationToken ct = default)
    {
        return await _dbSet.FirstOrDefaultAsync(x => x.UserId == userId, ct);
    }

    public async Task<Pass?> GetByUserForUpdateAsync(long userId, CancellationToken ct = default)
    {
        var passes = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM passes WHERE user_id = {userId} FOR NO KEY UPDATE")
            .ToListAsync(ct);

        return passes.SingleOrDefault();
    }

    // решение: абонементы нескольких клиентов блокируются одним запросом в порядке user_id. Когда все
    // транзакции берут их в одном порядке, они не могут ждать друг друга по кругу, то есть дедлока нет.
    public async Task<List<Pass>> GetByUsersForUpdateAsync(IEnumerable<long> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().Order().ToArray();

        if (ids.Length == 0)
        {
            return [];
        }

        return await _dbSet
            .FromSqlInterpolated($"SELECT * FROM passes WHERE user_id = ANY({ids}) ORDER BY user_id FOR NO KEY UPDATE")
            .ToListAsync(ct);
    }
}
