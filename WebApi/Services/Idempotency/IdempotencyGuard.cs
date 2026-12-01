using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace WebApi.Services.Idempotency;

public static class IdempotencyScopes
{
    public const string Enrollment = "enrollment";

    public const string Waitlist = "waitlist";
}

public sealed class IdempotencyGuard
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IUnitOfWork _unitOfWork;
    private readonly ClubClock _clock;

    public IdempotencyGuard(IUnitOfWork unitOfWork, ClubClock clock)
    {
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    // решение: ключ действует в пределах пользователя и эндпоинта. Повторы с одним ключом
    // сериализуются advisory-блокировкой: второй запрос ждёт первый и получает его ответ,
    // а не, скажем, capacity-exceeded из-за места, которое занял сам первый запрос.
    public async Task<IdempotencyCheck<TResponse>> BeginAsync<TResponse>(
        IdempotencyRequest request,
        CancellationToken ct)
    {
        await _unitOfWork.Idempotency.AcquireLockAsync(request.LockKey, ct);

        var record = await _unitOfWork.Idempotency.FindAsync(request.UserId, request.Scope, request.KeyHash, ct);

        if (record is null)
        {
            return IdempotencyCheck<TResponse>.New;
        }

        // решение: тот же ключ с другим телом — ошибка клиента; отвечаем 409 со своей причиной
        // idempotency-key-reused, а не молча отдаём ответ на другой запрос.
        if (record.RequestHash != request.RequestHash)
        {
            return IdempotencyCheck<TResponse>.Mismatch;
        }

        var response = JsonSerializer.Deserialize<TResponse>(record.ResponseBody, SerializerOptions)!;

        return IdempotencyCheck<TResponse>.Replay(response);
    }

    // решение: сохраняется только успешный ответ. Отказ (409) не запоминаем — повтор с тем же
    // ключом проверяется заново, ведь состояние могло измениться и запрос теперь пройдёт.
    public async Task RememberAsync<TResponse>(IdempotencyRequest request, TResponse response, CancellationToken ct)
    {
        await _unitOfWork.Idempotency.CreateAsync(new IdempotencyRecord
        {
            UserId = request.UserId,
            Scope = request.Scope,
            KeyHash = request.KeyHash,
            RequestHash = request.RequestHash,
            ResponseBody = JsonSerializer.Serialize(response, SerializerOptions),
            CreatedAt = _clock.UtcNow
        }, ct);
    }
}

public sealed class IdempotencyRequest
{
    public IdempotencyRequest(long userId, string scope, string key, string requestFingerprint)
    {
        UserId = userId;
        Scope = scope;
        KeyHash = Hash(key);
        RequestHash = Hash(requestFingerprint);

        var lockSource = SHA256.HashData(Encoding.UTF8.GetBytes($"{userId}:{scope}:{KeyHash}"));
        LockKey = BinaryPrimitives.ReadInt64BigEndian(lockSource);
    }

    public long UserId { get; }

    public string Scope { get; }

    public string KeyHash { get; }

    public string RequestHash { get; }

    public long LockKey { get; }

    public static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}

public sealed class IdempotencyCheck<TResponse>
{
    private IdempotencyCheck(bool isMismatch, TResponse? response)
    {
        IsMismatch = isMismatch;
        Response = response;
    }

    public static IdempotencyCheck<TResponse> New { get; } = new(false, default);

    public static IdempotencyCheck<TResponse> Mismatch { get; } = new(true, default);

    public bool IsMismatch { get; }

    public TResponse? Response { get; }

    public bool IsReplay => Response is not null;

    public static IdempotencyCheck<TResponse> Replay(TResponse response)
    {
        return new IdempotencyCheck<TResponse>(false, response);
    }
}
