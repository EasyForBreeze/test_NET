namespace DataAccessLayer.Models;

public sealed class RoomLoadRow
{
    public DateOnly Date { get; init; }

    public long RoomId { get; init; }

    public string RoomName { get; init; } = null!;

    public int ClassesCount { get; init; }

    public int TotalCapacity { get; init; }

    public int BookedSeats { get; init; }
}
