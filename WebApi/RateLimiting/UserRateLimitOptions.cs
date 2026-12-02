namespace WebApi.RateLimiting;

public sealed class UserRateLimitOptions
{
    public string KeyPrefix { get; set; } = "club:rate-limit";

    public int PermitLimit { get; set; } = 60;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}
