using DataAccessLayer.UnitOfWork;
using WebApi.Contracts;
using WebApi.Contracts.Analytics;

namespace WebApi.Services.Analytics;

public sealed class AnalyticsService
{
    private readonly IUnitOfWork _unitOfWork;

    public AnalyticsService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<RoomLoadResponse> GetRoomLoadAsync(
        DateOnly from,
        DateOnly to,
        long? roomId,
        CancellationToken ct)
    {
        var rows = await _unitOfWork.Class.GetRoomLoadAsync(from, to, roomId, ct);

        return new RoomLoadResponse
        {
            Items = rows
                .Select(row => new RoomLoadItemResponse
                {
                    Date = row.Date,
                    Room = new RoomResponse
                    {
                        Id = row.RoomId,
                        Name = row.RoomName
                    },
                    ClassesCount = row.ClassesCount,
                    TotalCapacity = row.TotalCapacity,
                    BookedSeats = row.BookedSeats
                })
                .ToList()
        };
    }
}
