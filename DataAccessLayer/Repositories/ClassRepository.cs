using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using DataAccessLayer.Models;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class ClassRepository : GenericRepository<Class>, IClassRepository
{
    public ClassRepository(DbSet<Class> dbSet)
        : base(dbSet)
    {
    }

    public async Task<Class?> GetWithEnrollmentsAsync(long id, CancellationToken ct = default)
    {
        return await _dbSet
            .Include(x => x.Enrollments)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    // решение: все изменения мест идут под блокировкой строки занятия. Так проверка вместимости
    // и запись брони не разъезжаются при параллельных запросах на одно занятие. Сама строка не
    // меняется, поэтому хватает FOR NO KEY UPDATE: он не конфликтует с FOR KEY SHARE проверок FK.
    public async Task<Class?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        var classes = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM classes WHERE id = {id} FOR NO KEY UPDATE")
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        return classes.SingleOrDefault();
    }

    public async Task<List<ScheduleRow>> GetScheduleAsync(
        ScheduleFilter filter,
        long userId,
        CancellationToken ct = default)
    {
        var query = _dbSet
            .AsNoTracking()
            .Where(x => x.StartsAt >= filter.FromInclusive && x.StartsAt < filter.ToExclusive);

        if (filter.RoomId is { } roomId)
        {
            query = query.Where(x => x.RoomId == roomId);
        }

        if (filter.After is { } after)
        {
            query = query.Where(x => EF.Functions.GreaterThan(
                ValueTuple.Create(x.StartsAt, x.Id),
                ValueTuple.Create(after.StartsAt, after.ClassId)));
        }

        return await query
            .OrderBy(x => x.StartsAt)
            .ThenBy(x => x.Id)
            .Take(filter.Take)
            .Select(x => new ScheduleRow
            {
                ClassId = x.Id,
                Title = x.Title,
                StartsAt = x.StartsAt,
                DurationMinutes = x.DurationMinutes,
                RoomId = x.RoomId,
                RoomName = x.Room.Name,
                Capacity = x.Capacity,
                BookedSeats = x.Enrollments
                    .Where(e => e.Status == EnrollmentStatuses.Active)
                    .Sum(e => e.Seats),
                MySeats = x.Enrollments
                    .Where(e => e.Status == EnrollmentStatuses.Active && e.UserId == userId)
                    .Sum(e => e.Seats)
            })
            .ToListAsync(ct);
    }

    // решение: день считается через AT TIME ZONE 'UTC', чтобы дата не зависела от часового пояса
    // сессии Postgres; период задан диапазоном по starts_at, чтобы работал индекс. Границу «день
    // после to» считает Postgres: в .NET to.AddDays(1) падает на 9999-12-31.
    public async Task<List<RoomLoadRow>> GetRoomLoadAsync(
        DateOnly from,
        DateOnly to,
        long? roomId,
        CancellationToken ct = default)
    {
        var filterByRoom = roomId.HasValue;
        var roomValue = roomId ?? 0;

        return await _dbSet.GetContext().Database
            .SqlQuery<RoomLoadRow>($"""
                SELECT (c.starts_at AT TIME ZONE 'UTC')::date AS "Date",
                       c.room_id AS "RoomId",
                       r.name AS "RoomName",
                       count(*)::int AS "ClassesCount",
                       sum(c.capacity)::int AS "TotalCapacity",
                       coalesce(sum(b.seats), 0)::int AS "BookedSeats"
                FROM classes c
                JOIN rooms r ON r.id = c.room_id
                LEFT JOIN LATERAL (
                    SELECT sum(e.seats) AS seats
                    FROM enrollments e
                    WHERE e.class_id = c.id AND e.status = 'active'
                ) b ON TRUE
                WHERE NOT c.is_cancelled
                  AND c.starts_at >= ({from}::date)::timestamp AT TIME ZONE 'UTC'
                  AND c.starts_at < ({to}::date + 1)::timestamp AT TIME ZONE 'UTC'
                  AND (NOT {filterByRoom} OR c.room_id = {roomValue})
                GROUP BY 1, 2, 3
                ORDER BY 1, 2
                """)
            .ToListAsync(ct);
    }
}
