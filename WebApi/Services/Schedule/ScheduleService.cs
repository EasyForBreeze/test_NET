using DataAccessLayer.Models;
using DataAccessLayer.UnitOfWork;
using WebApi.Contracts;
using WebApi.Contracts.Schedule;

namespace WebApi.Services.Schedule;

public sealed record ScheduleQuery(DateTime From, DateTime To, long? RoomId, int Limit, ScheduleCursor? After);

public sealed class ScheduleService
{
    private readonly IUnitOfWork _unitOfWork;

    public ScheduleService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<ScheduleResponse> GetAsync(long userId, ScheduleQuery query, CancellationToken ct)
    {
        var rows = await _unitOfWork.Class.GetScheduleAsync(
            new ScheduleFilter(query.From, query.To, query.RoomId, query.After, query.Limit + 1),
            userId,
            ct);

        var hasMore = rows.Count > query.Limit;
        var page = hasMore ? rows.Take(query.Limit).ToList() : rows;

        return new ScheduleResponse
        {
            Items = page
                .Select(row => new ScheduleItemResponse
                {
                    ClassId = row.ClassId,
                    Title = row.Title,
                    StartsAt = row.StartsAt,
                    DurationMinutes = row.DurationMinutes,
                    Room = new RoomResponse
                    {
                        Id = row.RoomId,
                        Name = row.RoomName
                    },
                    Capacity = row.Capacity,
                    FreeSeats = Math.Max(0, row.Capacity - row.BookedSeats),
                    MySeats = row.MySeats
                })
                .ToList(),
            ContinuationToken = hasMore
                ? ContinuationToken.Encode(
                    new ScheduleCursor(page[^1].StartsAt, page[^1].ClassId),
                    ContinuationToken.Fingerprint(query.From, query.To, query.RoomId))
                : null
        };
    }
}
