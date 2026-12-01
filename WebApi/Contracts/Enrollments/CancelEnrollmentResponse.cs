namespace WebApi.Contracts.Enrollments;

public sealed class CancelEnrollmentResponse
{
    public long Id { get; init; }

    public string Status { get; init; } = null!;

    public int RefundedVisits { get; init; }
}
