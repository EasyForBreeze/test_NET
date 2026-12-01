namespace WebApi.Services;

public enum ServiceErrorKind
{
    NotFound,
    Conflict
}

public sealed record ServiceError(ServiceErrorKind Kind, string? Reason = null)
{
    public static ServiceError NotFound { get; } = new(ServiceErrorKind.NotFound);

    public static ServiceError Conflict(string reason)
    {
        return new ServiceError(ServiceErrorKind.Conflict, reason);
    }
}

public interface IServiceResult
{
    bool IsSuccess { get; }
}

public sealed class ServiceResult<T> : IServiceResult
{
    private ServiceResult(T? value, ServiceError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public ServiceError? Error { get; }

    public bool IsSuccess => Error is null;

    public static ServiceResult<T> Success(T value)
    {
        return new ServiceResult<T>(value, null);
    }

    public static ServiceResult<T> Failure(ServiceError error)
    {
        return new ServiceResult<T>(default, error);
    }

    public static implicit operator ServiceResult<T>(ServiceError error)
    {
        return Failure(error);
    }
}
