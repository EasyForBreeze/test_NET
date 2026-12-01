namespace WebApi.Tests.Infrastructure;

public sealed class TestClock : TimeProvider
{
    public static readonly DateTimeOffset DefaultNow = TruncateToSecond(DateTimeOffset.UtcNow);

    private readonly object _sync = new();
    private DateTimeOffset _now = DefaultNow;

    public DateTime UtcNow => GetUtcNow().UtcDateTime;

    public DateOnly Today => DateOnly.FromDateTime(UtcNow);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _now;
        }
    }

    public void Set(DateTime utcNow)
    {
        lock (_sync)
        {
            _now = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
        }
    }

    public void Advance(TimeSpan delta)
    {
        lock (_sync)
        {
            _now = _now.Add(delta);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _now = DefaultNow;
        }
    }

    private static DateTimeOffset TruncateToSecond(DateTimeOffset value)
    {
        return new DateTimeOffset(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
    }
}
