using DataAccessLayer.UnitOfWork;

namespace WebApi.Services.Idempotency;

// решение: ответы для повторов хранятся Retention (по умолчанию сутки), затем удаляются фоновой
// задачей пачками, чтобы таблица не росла бесконечно и удаление не держало долгих блокировок.
// Повтор с ключом старше срока считается новым запросом. Удаление идемпотентно, поэтому несколько
// экземпляров приложения могут чистить одновременно.
public sealed class IdempotencyCleanup : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IdempotencyOptions _options;
    private readonly ClubClock _clock;
    private readonly ILogger<IdempotencyCleanup> _logger;

    public IdempotencyCleanup(
        IServiceScopeFactory scopes,
        IdempotencyOptions options,
        ClubClock clock,
        ILogger<IdempotencyCleanup> logger)
    {
        _scopes = scopes;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var cutoff = _clock.UtcNow - _options.Retention;
        var total = 0;

        while (true)
        {
            using var scope = _scopes.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var deleted = await unitOfWork.Idempotency.DeleteCreatedBeforeAsync(cutoff, _options.CleanupBatchSize, ct);

            total += deleted;

            if (deleted < _options.CleanupBatchSize)
            {
                return total;
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.CleanupInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var deleted = await CleanupAsync(stoppingToken);

                if (deleted > 0)
                {
                    _logger.LogInformation("Deleted {Count} expired idempotency records", deleted);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "Idempotency cleanup failed");
            }
        }
    }
}
