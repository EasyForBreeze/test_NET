using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Auth;
using WebApi.Contracts.Analytics;
using WebApi.Http;
using WebApi.RateLimiting;
using WebApi.Services.Analytics;

namespace WebApi.Controllers;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[UserRateLimited]
[Route("analytics")]
public class AnalyticsController : BaseApiController
{
    private readonly AnalyticsService _analytics;

    public AnalyticsController(AnalyticsService analytics)
    {
        _analytics = analytics;
    }

    [HttpGet("load")]
    [ProducesResponseType<RoomLoadResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLoad(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? roomId,
        CancellationToken ct)
    {
        if (!IsoParsing.TryParseDate(from, out var fromDate))
        {
            ModelState.AddModelError(nameof(from), "from is required and must be a date in yyyy-MM-dd format.");
        }

        if (!IsoParsing.TryParseDate(to, out var toDate))
        {
            ModelState.AddModelError(nameof(to), "to is required and must be a date in yyyy-MM-dd format.");
        }
        else if (ModelState.IsValid && toDate < fromDate)
        {
            ModelState.AddModelError(nameof(to), "to must not be earlier than from.");
        }

        var roomFilter = ReadOptionalId(roomId, nameof(roomId));

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Ok(await _analytics.GetRoomLoadAsync(fromDate, toDate, roomFilter, ct));
    }
}
