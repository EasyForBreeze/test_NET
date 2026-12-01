namespace WebApi.Contracts.Waitlist;

public sealed class LeaveWaitlistResponse
{
    public long Id { get; init; }

    public string Status { get; init; } = null!;
}
