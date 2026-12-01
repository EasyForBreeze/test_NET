namespace WebApi.RateLimiting;

public interface IUserRateLimiter
{
    Task<RateLimitDecision> AcquireAsync(long userId, CancellationToken ct);
}

public sealed record RateLimitDecision(bool IsAllowed, TimeSpan RetryAfter)
{
    public static RateLimitDecision Allowed { get; } = new(true, TimeSpan.Zero);

    public static RateLimitDecision Rejected(TimeSpan retryAfter)
    {
        return new RateLimitDecision(false, retryAfter);
    }
}
