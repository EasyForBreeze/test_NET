using System.Net;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class RateLimitTests : ApiTestBase
{
    private const string ScheduleUrl = "/schedule?from=2030-01-01T00:00:00Z&to=2030-01-01T01:00:00Z";

    [TestMethod]
    public async Task Sixty_first_request_in_a_minute_is_rejected()
    {
        var user = await TestData.CreateUserAsync();

        for (var i = 0; i < 30; i++)
        {
            await (await user.Client.GetAsync(ScheduleUrl)).ShouldHaveStatusAsync(HttpStatusCode.OK);
        }

        for (var i = 0; i < 30; i++)
        {
            await (await user.Client.GetAsync("/enrollments/abc")).ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        }

        var rejected = await user.Client.GetAsync(ScheduleUrl);

        Assert.AreEqual(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.IsTrue(rejected.Headers.RetryAfter is not null);
        Assert.AreEqual(429, (await rejected.ReadJsonAsync()).GetProperty("status").GetInt32());
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await user.EnrollAsync(1, 1)).StatusCode);
    }

    [TestMethod]
    public async Task Limit_is_per_user()
    {
        var user = await TestData.CreateUserAsync();
        var other = await TestData.CreateUserAsync();

        for (var i = 0; i < 60; i++)
        {
            await user.Client.GetAsync(ScheduleUrl);
        }

        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await user.Client.GetAsync(ScheduleUrl)).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await other.Client.GetAsync(ScheduleUrl)).StatusCode);
    }

    [TestMethod]
    public async Task Forbidden_requests_count_towards_limit()
    {
        var user = await TestData.CreateUserAsync();

        for (var i = 0; i < 60; i++)
        {
            await (await user.Client.GetAsync("/analytics/load?from=2030-01-01&to=2030-01-01"))
                .ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        }

        Assert.AreEqual(
            HttpStatusCode.TooManyRequests,
            (await user.Client.GetAsync("/analytics/load?from=2030-01-01&to=2030-01-01")).StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await user.Client.GetAsync(ScheduleUrl)).StatusCode);
    }

    [TestMethod]
    public async Task Login_is_not_limited()
    {
        var client = TestHost.Factory.CreateClient();

        for (var i = 0; i < 65; i++)
        {
            var response = await client.PostJsonAsync("/auth/login", new { email = "nobody@club.test", password = "x" });
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
