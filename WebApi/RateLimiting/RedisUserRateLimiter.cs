using System.Threading.RateLimiting;
using StackExchange.Redis;

namespace WebApi.RateLimiting;

// решение: лимит считается скользящим окном в Redis. Фиксированное окно пропускает до
// 120 запросов на стыке минут, а счётчик в памяти процесса не работает, когда экземпляров
// приложения несколько. Lua-скрипт делает проверку и запись одной атомарной операцией,
// а время берёт у самого Redis, чтобы расхождение часов экземпляров не сдвигало окно.
public sealed class RedisUserRateLimiter : IUserRateLimiter, IDisposable
{
    private const int FallbackSegmentsPerWindow = 6;

    private const string Script = """
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        local window = tonumber(ARGV[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now - window)
        local count = redis.call('ZCARD', KEYS[1])
        if count < tonumber(ARGV[2]) then
            redis.call('ZADD', KEYS[1], now, ARGV[3])
            redis.call('PEXPIRE', KEYS[1], window)
            return 0
        end
        local oldest = redis.call('ZRANGE', KEYS[1], 0, 0, 'WITHSCORES')
        return tonumber(oldest[2]) + window - now
        """;

    public static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(5);

    private readonly IConnectionMultiplexer _connection;
    private readonly UserRateLimitOptions _options;
    private readonly ILogger<RedisUserRateLimiter> _logger;
    private readonly TimeProvider _time;
    private readonly PartitionedRateLimiter<long> _fallback;
    private long _brokenUntilTicks;

    public RedisUserRateLimiter(
        IConnectionMultiplexer connection,
        UserRateLimitOptions options,
        ILogger<RedisUserRateLimiter> logger,
        TimeProvider time)
    {
        _connection = connection;
        _options = options;
        _logger = logger;
        _time = time;
        _fallback = PartitionedRateLimiter.Create<long, long>(userId => RateLimitPartition.GetSlidingWindowLimiter(
            userId,
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = options.PermitLimit,
                Window = options.Window,
                SegmentsPerWindow = FallbackSegmentsPerWindow,
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    }

    public static string Key(long userId)
    {
        return $"club:rate-limit:{userId}";
    }

    public async Task<RateLimitDecision> AcquireAsync(long userId, CancellationToken ct)
    {
        if (!TryUseRedis())
        {
            return AcquireLocally(userId);
        }

        var windowMs = (long)_options.Window.TotalMilliseconds;

        try
        {
            var result = await _connection.GetDatabase().ScriptEvaluateAsync(
                Script,
                [Key(userId)],
                [windowMs, _options.PermitLimit, Guid.NewGuid().ToString("N")]);

            if (Interlocked.Exchange(ref _brokenUntilTicks, 0) != 0)
            {
                _logger.LogInformation("Redis rate limiter is available again");
            }

            var retryAfterMs = (long)result;

            return retryAfterMs <= 0
                ? RateLimitDecision.Allowed
                : RateLimitDecision.Rejected(TimeSpan.FromMilliseconds(retryAfterMs));
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            // решение: при недоступном или зависшем Redis лимит не снимается, а считается в памяти
            // экземпляра: отказать всем из-за сбоя Redis хуже, а совсем без лимита сбой открывает
            // дорогу перегрузке. При N экземплярах худший случай — N×лимит, а не бесконечность.
            // RedisTimeoutException не наследует RedisException, поэтому ловим его отдельно.
            var brokenUntil = (_time.GetUtcNow() + BreakDuration).UtcTicks;

            if (Interlocked.Exchange(ref _brokenUntilTicks, brokenUntil) == 0)
            {
                _logger.LogError(exception, "Redis rate limiter is unavailable, per-instance limit applied");
            }

            return AcquireLocally(userId);
        }
    }

    // решение: после сбоя Redis не опрашивается BreakDuration: иначе при зависшем Redis каждый запрос
    // ждал бы таймаут, а лог заполнялся ошибкой на каждый запрос. Затем Redis проверяет один запрос,
    // остальные до его ответа считаются в памяти; ошибка пишется в лог один раз за сбой.
    private bool TryUseRedis()
    {
        var brokenUntil = Interlocked.Read(ref _brokenUntilTicks);

        if (brokenUntil == 0)
        {
            return true;
        }

        var now = _time.GetUtcNow().UtcTicks;

        return now >= brokenUntil
            && Interlocked.CompareExchange(ref _brokenUntilTicks, now + BreakDuration.Ticks, brokenUntil) == brokenUntil;
    }

    public void Dispose()
    {
        _fallback.Dispose();
    }

    private RateLimitDecision AcquireLocally(long userId)
    {
        using var lease = _fallback.AttemptAcquire(userId);

        if (lease.IsAcquired)
        {
            return RateLimitDecision.Allowed;
        }

        return RateLimitDecision.Rejected(
            lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : _options.Window);
    }
}
