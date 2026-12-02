using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.RateLimiting;

// решение: лимит проверяется до авторизации и привязки модели, поэтому в счёт идут и запросы,
// которые закончатся 400, 403 или 404: 61-й запрос получает 429 независимо от его содержимого.
public sealed class UserRateLimitMiddleware
{
    private readonly RequestDelegate _next;

    public UserRateLimitMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IUserRateLimiter limiter,
        IProblemDetailsService problemDetailsService)
    {
        var limited = context.GetEndpoint()?.Metadata.GetMetadata<UserRateLimitedAttribute>() is not null;
        var userIdValue = context.User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!limited || !long.TryParse(userIdValue, CultureInfo.InvariantCulture, out var userId))
        {
            await _next(context);
            return;
        }

        var decision = await limiter.AcquireAsync(userId, context.RequestAborted);

        if (decision.IsAllowed)
        {
            await _next(context);
            return;
        }

        var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(decision.RetryAfter.TotalSeconds));

        var unavailable = decision.Status == RateLimitStatus.Unavailable;
        context.Response.StatusCode = unavailable ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        await problemDetailsService.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = context.Response.StatusCode,
                Title = unavailable ? "Service Unavailable" : "Too Many Requests",
                Detail = unavailable ? "Request rate limiter is temporarily unavailable." : "Request rate limit exceeded."
            }
        });
    }
}
