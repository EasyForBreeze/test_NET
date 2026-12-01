using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using WebApi.Contracts.Enrollments;
using WebApi.RateLimiting;
using WebApi.Services.Enrollments;

namespace WebApi.Controllers;

[ApiController]
[Authorize]
[UserRateLimited]
[Route("enrollments")]
public class EnrollmentsController : BaseApiController
{
    private readonly EnrollmentService _enrollments;
    private readonly EnrollmentCardService _cards;

    public EnrollmentsController(EnrollmentService enrollments, EnrollmentCardService cards)
    {
        _enrollments = enrollments;
        _cards = cards;
    }

    [HttpPost]
    [ProducesResponseType<EnrollmentResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CreateEnrollmentRequest? request,
        CancellationToken ct)
    {
        if ((RequireBody(request) ?? RequireIdempotencyKey(idempotencyKey)) is { } invalid)
        {
            return invalid;
        }

        var result = await _enrollments.CreateAsync(CurrentUserId, idempotencyKey!, request!, ct);

        return FromResult(result, response => CreatedAtAction(nameof(Get), new { id = response.Id }, response));
    }

    [HttpPost("{id}/seats")]
    [ProducesResponseType<EnrollmentCardResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangeSeats(
        long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ChangeSeatsRequest? request,
        CancellationToken ct)
    {
        if (RequireBody(request) is { } invalid)
        {
            return invalid;
        }

        var result = await _enrollments.ChangeSeatsAsync(CurrentUserId, id, request!.Seats, ct);

        return FromResult(result, Ok);
    }

    [HttpPost("{id}/cancel")]
    [ProducesResponseType<CancelEnrollmentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(long id, CancellationToken ct)
    {
        var result = await _enrollments.CancelAsync(CurrentUserId, id, ct);

        return FromResult(result, Ok);
    }

    [HttpGet("{id}")]
    [ProducesResponseType<EnrollmentCardResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var result = await _cards.GetAsync(CurrentUserId, id, ct);

        return FromResult(result, Ok);
    }
}
