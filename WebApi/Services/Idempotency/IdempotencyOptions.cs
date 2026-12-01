namespace WebApi.Services.Idempotency;

public sealed class IdempotencyOptions
{
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(10);

    public int CleanupBatchSize { get; set; } = 1000;
}
