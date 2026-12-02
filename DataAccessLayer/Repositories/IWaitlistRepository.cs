using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IWaitlistRepository : IGenericRepository<WaitlistEntry>
{
    Task<WaitlistEntry?> FindReadOnlyAsync(long id, CancellationToken ct = default);

    Task<WaitlistEntry?> GetForUpdateAsync(long id, CancellationToken ct = default);

    Task<List<WaitlistEntry>> GetWaitingForUpdateAsync(long classId, CancellationToken ct = default);

    IAsyncEnumerable<WaitlistEntry> GetPayableInQueueOrder(long classId, int freeSeats, DateOnly today, long refundUserId, int refund);

    Task<bool> IsWaitingAsync(long userId, long classId, CancellationToken ct = default);

    Task<int> GetPositionAsync(WaitlistEntry entry, CancellationToken ct = default);
}
