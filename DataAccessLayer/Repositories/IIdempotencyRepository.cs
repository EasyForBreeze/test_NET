using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IIdempotencyRepository : IGenericRepository<IdempotencyRecord>
{
    Task AcquireLockAsync(long lockKey, CancellationToken ct = default);

    Task<IdempotencyRecord?> FindAsync(long userId, string scope, string keyHash, CancellationToken ct = default);

    Task<int> DeleteCreatedBeforeAsync(DateTime cutoff, int batchSize, CancellationToken ct = default);
}
