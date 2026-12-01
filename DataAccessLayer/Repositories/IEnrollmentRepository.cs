using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using DataAccessLayer.Models;

namespace DataAccessLayer.Repositories;

public interface IEnrollmentRepository : IGenericRepository<Enrollment>
{
    Task<List<Enrollment>> GetByUserAsync(long userId, CancellationToken ct = default);

    Task<Enrollment?> FindReadOnlyAsync(long id, CancellationToken ct = default);

    Task<EnrollmentCardRow?> GetCardAsync(long id, long userId, CancellationToken ct = default);

    Task<Enrollment?> GetForUpdateAsync(long id, CancellationToken ct = default);

    Task<int> GetActiveSeatsAsync(long classId, CancellationToken ct = default);
}
