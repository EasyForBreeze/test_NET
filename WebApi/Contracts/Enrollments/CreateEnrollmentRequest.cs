using System.ComponentModel.DataAnnotations;

namespace WebApi.Contracts.Enrollments;

public sealed class CreateEnrollmentRequest
{
    public required long ClassId { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "seats must be at least 1.")]
    public required int Seats { get; init; }
}
