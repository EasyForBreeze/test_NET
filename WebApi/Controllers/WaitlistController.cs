using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using WebApi.Contracts.Waitlist;
using WebApi.RateLimiting;
using WebApi.Services.Waitlist;

namespace WebApi.Controllers;

[ApiController]
[Authorize]
[UserRateLimited]
[Route("enrollments/waitlist")]
public class WaitlistController : BaseApiController
{
    private readonly WaitlistService _waitlist;

    public WaitlistController(WaitlistService waitlist)
    {
        _waitlist = waitlist;
    }

    [HttpPost]
    [ProducesResponseType<WaitlistEntryResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Join(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JoinWaitlistRequest? request,
        CancellationToken ct)
    {
        if ((RequireBody(request) ?? RequireIdempotencyKey(idempotencyKey)) is { } invalid)
        {
            return invalid;
        }

        var result = await _waitlist.JoinAsync(CurrentUserId, idempotencyKey!, request!, ct);

        return FromResult(result, response => StatusCode(StatusCodes.Status201Created, response));
    }

    [HttpPost("{id}/cancel")]
    [ProducesResponseType<LeaveWaitlistResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Leave(long id, CancellationToken ct)
    {
        var result = await _waitlist.LeaveAsync(CurrentUserId, id, ct);

        return FromResult(result, Ok);
    }
}
