using System.Net;
using WebApi.Contracts.Enrollments;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class CreateEnrollmentTests : ApiTestBase
{
    [TestMethod]
    public async Task Creates_enrollment_and_charges_pass()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);

        var response = await user.EnrollAsync(scheduledClass.Id, 2);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("id", "classId", "seats", "status", "createdAt");
        Assert.AreEqual(scheduledClass.Id, json.GetProperty("classId").GetInt64());
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
        Assert.AreEqual("active", json.GetProperty("status").GetString());
        Assert.AreEqual(Clock.UtcNow, json.GetProperty("createdAt").GetDateTime().ToUniversalTime());
        Assert.AreEqual(3, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(2, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Response_created_at_matches_value_stored_in_database()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        Clock.Set(Clock.UtcNow.AddTicks(1234567));

        var created = await user.EnrollOkAsync(scheduledClass.Id, 1);

        var stored = await TestData.GetEnrollmentAsync(created.Id);
        Assert.AreEqual(stored.CreatedAt, created.CreatedAt.ToUniversalTime());
    }

    [TestMethod]
    public async Task Allows_several_enrollments_of_one_user_on_one_class()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();

        var first = await user.EnrollOkAsync(scheduledClass.Id, 1);
        var second = await user.EnrollOkAsync(scheduledClass.Id, 2);

        Assert.AreNotEqual(first.Id, second.Id);
        Assert.AreEqual(3, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Requires_token()
    {
        var client = TestHost.Factory.CreateClient();

        var response = await client.PostJsonAsync("/enrollments", new { classId = 1, seats = 1 }, "key");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public async Task Rejects_missing_or_blank_idempotency_key(string? key)
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();

        var response = await user.Client.PostJsonAsync("/enrollments", new { classId = scheduledClass.Id, seats = 1 }, key);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        Assert.AreEqual(0, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    [DataRow("{\"classId\": 1, \"seats\": 0}")]
    [DataRow("{\"classId\": 1, \"seats\": -2}")]
    [DataRow("{\"seats\": 1}")]
    [DataRow("{\"classId\": 1}")]
    [DataRow("{\"classId\": \"abc\", \"seats\": 1}")]
    [DataRow("{\"classId\": \"1\", \"seats\": 1}")]
    [DataRow("{\"classId\": 1, \"seats\": 1.5}")]
    [DataRow("{\"classId\": null, \"seats\": 1}")]
    [DataRow("{\"classId\": 1, \"seats\": ")]
    [DataRow("")]
    public async Task Rejects_invalid_body(string body)
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.PostJsonAsync("/enrollments", body, "key");

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Rejects_request_without_body_and_content_type()
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.PostJsonAsync("/enrollments", null, "key");

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [TestMethod]
    public async Task Ignores_unknown_fields()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();

        var response = await user.Client.PostJsonAsync(
            "/enrollments",
            $"{{\"classId\": {scheduledClass.Id}, \"seats\": 1, \"comment\": \"hi\"}}",
            Guid.NewGuid().ToString());

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [TestMethod]
    public async Task Returns_404_for_unknown_class()
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.EnrollAsync(long.MaxValue, 1);

        await response.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task Rejects_when_capacity_exceeded_without_side_effects()
    {
        var other = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 5);
        await TestData.CreateEnrollmentAsync(other.Id, scheduledClass.Id, 4);
        await TestData.CreateEnrollmentAsync(other.Id, scheduledClass.Id, 3, "cancelled");

        var response = await user.EnrollAsync(scheduledClass.Id, 2);

        await response.ShouldBeConflictAsync("capacity-exceeded");
        Assert.AreEqual(10, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(4, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Takes_exactly_remaining_seats()
    {
        var other = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 5);
        await TestData.CreateEnrollmentAsync(other.Id, scheduledClass.Id, 3);

        await user.EnrollOkAsync(scheduledClass.Id, 2);

        Assert.AreEqual(5, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Rejects_when_pass_exhausted()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 1);
        var scheduledClass = await TestData.CreateClassAsync();

        var response = await user.EnrollAsync(scheduledClass.Id, 2);

        await response.ShouldBeConflictAsync("pass-exhausted");
        Assert.AreEqual(1, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Rejects_when_pass_expired()
    {
        var user = await TestData.CreateUserAsync(validForDays: -1);
        var scheduledClass = await TestData.CreateClassAsync();

        var response = await user.EnrollAsync(scheduledClass.Id, 1);

        await response.ShouldBeConflictAsync("pass-expired");
    }

    [TestMethod]
    public async Task Pass_valid_until_today_is_still_valid_for_a_class_next_month()
    {
        var user = await TestData.CreateUserAsync(validForDays: 0);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddDays(30));

        await user.EnrollOkAsync(scheduledClass.Id, 1);
    }

    [TestMethod]
    public async Task Rejects_started_class()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow);

        var response = await user.EnrollAsync(scheduledClass.Id, 1);

        await response.ShouldBeConflictAsync("class-started");
    }

    [TestMethod]
    public async Task Rejects_cancelled_class()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(isCancelled: true);

        var response = await user.EnrollAsync(scheduledClass.Id, 1);

        await response.ShouldBeConflictAsync("class-cancelled");
    }

    [TestMethod]
    public async Task Replay_with_same_key_and_body_returns_first_enrollment()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var key = Guid.NewGuid().ToString();

        var first = await (await user.EnrollAsync(scheduledClass.Id, 2, key)).ReadAsync<EnrollmentResponse>();
        Clock.Advance(TimeSpan.FromMinutes(5));
        var replay = await user.EnrollAsync(scheduledClass.Id, 2, key);

        await replay.ShouldHaveStatusAsync(HttpStatusCode.Created);
        var second = await replay.ReadAsync<EnrollmentResponse>();
        Assert.AreEqual(first!.Id, second!.Id);
        Assert.AreEqual(first.CreatedAt, second.CreatedAt);
        Assert.AreEqual(3, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(2, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Replay_returns_first_body_even_after_class_started()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(1));
        var key = Guid.NewGuid().ToString();
        await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ShouldHaveStatusAsync(HttpStatusCode.Created);

        Clock.Advance(TimeSpan.FromHours(2));
        var replay = await user.EnrollAsync(scheduledClass.Id, 1, key);

        await replay.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [TestMethod]
    public async Task Same_key_with_different_body_is_rejected()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var key = Guid.NewGuid().ToString();
        await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ShouldHaveStatusAsync(HttpStatusCode.Created);

        var response = await user.EnrollAsync(scheduledClass.Id, 2, key);

        await response.ShouldBeConflictAsync("idempotency-key-reused");
        Assert.AreEqual(4, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Same_key_from_different_users_creates_separate_enrollments()
    {
        var first = await TestData.CreateUserAsync();
        var second = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var key = Guid.NewGuid().ToString();

        var a = await (await first.EnrollAsync(scheduledClass.Id, 1, key)).ReadAsync<EnrollmentResponse>();
        var b = await (await second.EnrollAsync(scheduledClass.Id, 1, key)).ReadAsync<EnrollmentResponse>();

        Assert.AreNotEqual(a!.Id, b!.Id);
    }

    [TestMethod]
    public async Task Very_long_idempotency_key_is_accepted()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var key = new string('k', 20_000);

        await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ShouldHaveStatusAsync(HttpStatusCode.Created);
        await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ShouldHaveStatusAsync(HttpStatusCode.Created);

        Assert.AreEqual(1, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Failed_attempt_does_not_burn_the_key()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 0);
        var scheduledClass = await TestData.CreateClassAsync();
        var key = Guid.NewGuid().ToString();
        await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ShouldBeConflictAsync("pass-exhausted");

        await TestData.SetPassAsync(user.Id, 3, Clock.Today.AddDays(10));
        var retry = await user.EnrollAsync(scheduledClass.Id, 1, key);

        await retry.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [TestMethod]
    public async Task Concurrent_requests_never_exceed_capacity()
    {
        var scheduledClass = await TestData.CreateClassAsync(capacity: 5);
        var users = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => TestData.CreateUserAsync()));

        var responses = await Task.WhenAll(users.Select(user => user.EnrollAsync(scheduledClass.Id, 1)));

        Assert.AreEqual(5, responses.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.AreEqual(7, responses.Count(x => x.StatusCode == HttpStatusCode.Conflict));
        Assert.AreEqual(5, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Concurrent_replays_with_one_key_create_one_enrollment()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => user.EnrollAsync(scheduledClass.Id, 2, key)));

        Assert.IsTrue(responses.All(x => x.StatusCode == HttpStatusCode.Created));
        var ids = await Task.WhenAll(responses.Select(async x => (await x.ReadAsync<EnrollmentResponse>())!.Id));
        Assert.AreEqual(1, ids.Distinct().Count());
        Assert.AreEqual(8, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }
}
