namespace WebApi.Contracts.Enrollments;

public sealed class EnrollmentResponse
{
    public long Id { get; init; }

    public long ClassId { get; init; }

    public int Seats { get; init; }

    public string Status { get; init; } = null!;

    public DateTime CreatedAt { get; init; }
}
