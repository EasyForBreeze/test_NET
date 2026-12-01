using StackExchange.Redis;

namespace WebApi.Services.Caching;

public static class RedisConnectionOptions
{
    private const int OperationTimeoutMs = 1000;
    private const int ConnectTimeoutMs = 2000;

    // решение: Redis — вспомогательное хранилище, поэтому его недоступность не должна ни мешать
    // старту, ни задерживать запросы. Без соединения команды отказывают сразу (FailFast), а не ждут
    // 5 секунд в очереди, зависший Redis обрывается через секунду.
    public static ConfigurationOptions Create(string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);

        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;
        options.ConnectTimeout = ConnectTimeoutMs;
        options.SyncTimeout = OperationTimeoutMs;
        options.AsyncTimeout = OperationTimeoutMs;

        return options;
    }
}
