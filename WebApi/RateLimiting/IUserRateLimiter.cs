namespace WebApi.RateLimiting;

public interface IUserRateLimiter
{
    Task<RateLimitDecision> AcquireAsync(long userId, CancellationToken ct);
}

public enum RateLimitStatus
{
    Allowed,
    Rejected,
    Unavailable
}

public sealed record RateLimitDecision(RateLimitStatus Status, TimeSpan RetryAfter)
{
    public bool IsAllowed => Status == RateLimitStatus.Allowed;

    public static RateLimitDecision Allowed { get; } = new(RateLimitStatus.Allowed, TimeSpan.Zero);

    public static RateLimitDecision Rejected(TimeSpan retryAfter)
    {
        return new RateLimitDecision(RateLimitStatus.Rejected, retryAfter);
    }
}
