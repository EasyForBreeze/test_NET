using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace WebApi.Services;

public sealed class TransactionRunner
{
    private const int MaxAttempts = 3;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<TransactionRunner> _logger;

    public TransactionRunner(IUnitOfWork unitOfWork, ILogger<TransactionRunner> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    // решение: отказ откатывает транзакцию целиком — так «отказ не оставляет следов» держится
    // само собой. Дедлоки предотвращает единый порядок блокировок (занятие, затем абонементы по
    // user_id); повтор дедлока и конфликта сериализации остаётся страховкой на случай нового кода.
    public async Task<TResult> RunAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct)
        where TResult : IServiceResult
    {
        var context = _unitOfWork.DbContext;

        for (var attempt = 1; ; attempt++)
        {
            context.ChangeTracker.Clear();

            await using var transaction = await context.Database.BeginTransactionAsync(ct);

            try
            {
                var result = await operation(ct);

                if (result.IsSuccess)
                {
                    await transaction.CommitAsync(ct);
                }
                else
                {
                    await transaction.RollbackAsync(ct);
                    context.ChangeTracker.Clear();
                }

                return result;
            }
            catch (Exception exception) when (attempt < MaxAttempts && IsTransient(exception))
            {
                _logger.LogWarning(exception, "Transient database conflict, retrying (attempt {Attempt})", attempt);

                // решение: сначала откатываем — прерванная транзакция держит блокировки до ROLLBACK, —
                // затем случайная пауза, растущая с попыткой: участники дедлока, повторив сразу
                // и одновременно, снова сцепились бы в том же порядке.
                await transaction.RollbackAsync(CancellationToken.None);
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(10, 50) * attempt), ct);
            }
        }
    }

    public static bool IsTransient(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException
                {
                    SqlState: PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure
                })
            {
                return true;
            }
        }

        return false;
    }
}
