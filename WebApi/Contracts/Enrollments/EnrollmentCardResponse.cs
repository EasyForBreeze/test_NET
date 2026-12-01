namespace WebApi.Contracts.Enrollments;

public sealed class EnrollmentCardResponse
{
    public long Id { get; init; }

    public string Status { get; init; } = null!;

    public int Seats { get; init; }

    public DateTime CreatedAt { get; init; }

    public EnrollmentClassResponse Class { get; init; } = null!;

    public PassStateResponse Pass { get; init; } = null!;
}

public sealed class EnrollmentClassResponse
{
    public long Id { get; init; }

    public string Title { get; init; } = null!;

    public DateTime StartsAt { get; init; }

    public int DurationMinutes { get; init; }

    public bool IsCancelled { get; init; }

    public RoomResponse Room { get; init; } = null!;
}

public sealed class PassStateResponse
{
    public int RemainingVisits { get; init; }

    public DateOnly ValidUntil { get; init; }
}
