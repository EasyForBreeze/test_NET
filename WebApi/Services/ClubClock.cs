namespace WebApi.Services;

public sealed class ClubClock
{
    private readonly TimeProvider _timeProvider;

    public ClubClock(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    // решение: время усекаем до микросекунды — это точность timestamptz в Postgres, иначе одна
    // и та же бронь отдаёт разный createdAt из памяти и из базы.
    public DateTime UtcNow => Truncate(_timeProvider.GetUtcNow().UtcDateTime);

    public DateOnly Today => DateOnly.FromDateTime(UtcNow);

    public static DateTime Truncate(DateTime value)
    {
        var ticks = value.Ticks - value.Ticks % TimeSpan.TicksPerMicrosecond;

        return new DateTime(ticks, DateTimeKind.Utc);
    }
}
