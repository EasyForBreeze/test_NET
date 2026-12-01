namespace WebApi.Contracts.Schedule;

public sealed class ScheduleResponse
{
    public IReadOnlyList<ScheduleItemResponse> Items { get; init; } = [];

    public string? ContinuationToken { get; init; }
}

public sealed class ScheduleItemResponse
{
    public long ClassId { get; init; }

    public string Title { get; init; } = null!;

    public DateTime StartsAt { get; init; }

    public int DurationMinutes { get; init; }

    public RoomResponse Room { get; init; } = null!;

    public int Capacity { get; init; }

    public int FreeSeats { get; init; }

    public int MySeats { get; init; }
}
