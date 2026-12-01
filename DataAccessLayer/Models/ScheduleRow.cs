namespace DataAccessLayer.Models;

public sealed class ScheduleRow
{
    public long ClassId { get; init; }

    public string Title { get; init; } = null!;

    public DateTime StartsAt { get; init; }

    public int DurationMinutes { get; init; }

    public long RoomId { get; init; }

    public string RoomName { get; init; } = null!;

    public int Capacity { get; init; }

    public int BookedSeats { get; init; }

    public int MySeats { get; init; }
}
