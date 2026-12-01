namespace WebApi.Contracts.Analytics;

public sealed class RoomLoadResponse
{
    public IReadOnlyList<RoomLoadItemResponse> Items { get; init; } = [];
}

public sealed class RoomLoadItemResponse
{
    public DateOnly Date { get; init; }

    public RoomResponse Room { get; init; } = null!;

    public int ClassesCount { get; init; }

    public int TotalCapacity { get; init; }

    public int BookedSeats { get; init; }
}
