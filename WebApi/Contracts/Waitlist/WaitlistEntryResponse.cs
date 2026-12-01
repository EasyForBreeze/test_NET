namespace WebApi.Contracts.Waitlist;

public sealed class WaitlistEntryResponse
{
    public long Id { get; init; }

    public long ClassId { get; init; }

    public int Seats { get; init; }

    public int Position { get; init; }

    public DateTime CreatedAt { get; init; }
}
