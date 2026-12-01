using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class IdempotencyRepository : GenericRepository<IdempotencyRecord>, IIdempotencyRepository
{
    public IdempotencyRepository(DbSet<IdempotencyRecord> dbSet)
        : base(dbSet)
    {
    }

    public async Task AcquireLockAsync(long lockKey, CancellationToken ct = default)
    {
        await _dbSet.GetContext().Database
            .ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})", ct);
    }

    public async Task<IdempotencyRecord?> FindAsync(
        long userId,
        string scope,
        string keyHash,
        CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && x.Scope == scope && x.KeyHash == keyHash, ct);
    }

    public async Task<int> DeleteCreatedBeforeAsync(DateTime cutoff, int batchSize, CancellationToken ct = default)
    {
        return await _dbSet.GetContext().Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM idempotency_records
            WHERE id IN (
                SELECT id FROM idempotency_records
                WHERE created_at < {cutoff}
                ORDER BY created_at
                LIMIT {batchSize})
            """, ct);
    }
}
