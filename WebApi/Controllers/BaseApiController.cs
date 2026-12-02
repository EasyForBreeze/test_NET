using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using WebApi.Http;
using WebApi.Services;

namespace WebApi.Controllers;

public abstract class BaseApiController : ControllerBase
{
    protected long CurrentUserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    protected IActionResult FromResult<T>(ServiceResult<T> result, Func<T, IActionResult> onSuccess)
    {
        return result.IsSuccess ? onSuccess(result.Value!) : FromError(result.Error!);
    }

    protected IActionResult FromError(ServiceError error)
    {
        return error.Kind switch
        {
            ServiceErrorKind.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Not Found"),
            ServiceErrorKind.Conflict => ConflictProblem(error.Reason!),
            _ => throw new ArgumentOutOfRangeException(nameof(error))
        };
    }

    protected IActionResult ConflictProblem(string reason)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(
            HttpContext,
            StatusCodes.Status409Conflict,
            "Conflict",
            detail: $"The operation cannot be performed: {reason}.");

        problem.Extensions["reason"] = reason;

        return new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status409Conflict,
            ContentTypes = { "application/problem+json" }
        };
    }

    protected IActionResult? RequireIdempotencyKey(string? idempotencyKey)
    {
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return null;
        }

        ModelState.AddModelError("Idempotency-Key", "The Idempotency-Key header is required.");

        return ValidationProblem(ModelState);
    }

    // решение: запрос без тела и без Content-Type MVC отклоняет с 415 ещё до проверки тела, а контракт
    // требует 400 на отсутствующее тело. Поэтому пустое тело принимается как null и отклоняется здесь.
    protected IActionResult? RequireBody(object? body)
    {
        if (body is not null)
        {
            return null;
        }

        ModelState.AddModelError("body", "A non-empty request body is required.");

        return ValidationProblem(ModelState);
    }

    protected long? ReadOptionalId(string? value, string name)
    {
        if (!Request.Query.ContainsKey(name))
        {
            return null;
        }

        if (IsoParsing.TryParseId(value, out var id))
        {
            return id;
        }

        ModelState.AddModelError(name, $"{name} must be a number.");

        return null;
    }
}
