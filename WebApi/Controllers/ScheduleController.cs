using System.Globalization;
using DataAccessLayer.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Contracts.Schedule;
using WebApi.Http;
using WebApi.RateLimiting;
using WebApi.Services.Schedule;

namespace WebApi.Controllers;

[ApiController]
[Authorize]
[UserRateLimited]
[Route("schedule")]
public class ScheduleController : BaseApiController
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    private readonly ScheduleService _schedule;

    public ScheduleController(ScheduleService schedule)
    {
        _schedule = schedule;
    }

    [HttpGet]
    [ProducesResponseType<ScheduleResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? roomId,
        [FromQuery] string? limit,
        [FromQuery] string? continuationToken,
        CancellationToken ct)
    {
        if (!IsoParsing.TryParseUtcDateTime(from, out var fromValue))
        {
            ModelState.AddModelError(nameof(from), "from is required and must be an ISO 8601 date-time.");
        }

        if (!IsoParsing.TryParseUtcDateTime(to, out var toValue))
        {
            ModelState.AddModelError(nameof(to), "to is required and must be an ISO 8601 date-time.");
        }
        else if (ModelState.IsValid && toValue <= fromValue)
        {
            ModelState.AddModelError(nameof(to), "to must be later than from.");
        }

        var roomFilter = ReadOptionalId(roomId, nameof(roomId));

        var pageSize = DefaultLimit;

        if (Request.Query.ContainsKey(nameof(limit))
            && (!int.TryParse(limit, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out pageSize)
                || pageSize < 1
                || pageSize > MaxLimit))
        {
            ModelState.AddModelError(nameof(limit), $"limit must be between 1 and {MaxLimit}.");
        }

        ScheduleCursor? cursor = null;

        if (Request.Query.ContainsKey(nameof(continuationToken))
            && ModelState.IsValid
            && !ContinuationToken.TryDecode(
                continuationToken,
                ContinuationToken.Fingerprint(fromValue, toValue, roomFilter),
                out cursor))
        {
            ModelState.AddModelError(
                nameof(continuationToken),
                "continuationToken is invalid or was issued for different from/to/roomId.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var response = await _schedule.GetAsync(
            CurrentUserId,
            new ScheduleQuery(fromValue, toValue, roomFilter, pageSize, cursor),
            ct);

        return Ok(response);
    }
}
