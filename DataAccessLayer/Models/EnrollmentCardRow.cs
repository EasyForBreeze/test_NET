namespace DataAccessLayer.Models;

public sealed class EnrollmentCardRow
{
    public long Id { get; init; }

    public string Status { get; init; } = null!;

    public int Seats { get; init; }

    public DateTime CreatedAt { get; init; }

    public long ClassId { get; init; }

    public string ClassTitle { get; init; } = null!;

    public DateTime ClassStartsAt { get; init; }

    public int ClassDurationMinutes { get; init; }

    public bool ClassIsCancelled { get; init; }

    public long RoomId { get; init; }

    public string RoomName { get; init; } = null!;

    public int PassRemainingVisits { get; init; }

    public DateOnly PassValidUntil { get; init; }
}
