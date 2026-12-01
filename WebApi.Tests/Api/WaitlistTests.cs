using System.Net;
using WebApi.Contracts.Waitlist;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class WaitlistTests : ApiTestBase
{
    private static async Task<(TestUser Holder, DataAccessLayer.Entities.Class Class)> FullClassAsync(int capacity = 2)
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 20);
        var scheduledClass = await TestData.CreateClassAsync(capacity: capacity);
        await holder.EnrollOkAsync(scheduledClass.Id, capacity);
        return (holder, scheduledClass);
    }

    [TestMethod]
    public async Task Joins_queue_with_position()
    {
        var (_, scheduledClass) = await FullClassAsync();
        var first = await TestData.CreateUserAsync();
        var second = await TestData.CreateUserAsync();

        var firstResponse = await first.JoinWaitlistAsync(scheduledClass.Id, 1);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var secondEntry = await second.JoinWaitlistOkAsync(scheduledClass.Id, 2);

        await firstResponse.ShouldHaveStatusAsync(HttpStatusCode.Created);
        var json = await firstResponse.ReadJsonAsync();
        json.ShouldHaveExactly("id", "classId", "seats", "position", "createdAt");
        Assert.AreEqual(1, json.GetProperty("position").GetInt32());
        Assert.AreEqual(2, secondEntry.Position);
        Assert.AreEqual(2, secondEntry.Seats);
        Assert.AreEqual(scheduledClass.Id, secondEntry.ClassId);
    }

    [TestMethod]
    public async Task Queue_follows_arrival_order_even_if_clock_goes_back()
    {
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        var holding = await holder.EnrollOkAsync(scheduledClass.Id, 2);
        var first = await TestData.CreateUserAsync();
        var second = await TestData.CreateUserAsync();

        var firstEntry = await first.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        Clock.Advance(TimeSpan.FromMinutes(-1));
        var secondEntry = await second.JoinWaitlistOkAsync(scheduledClass.Id, 1);

        Assert.AreEqual(2, secondEntry.Position);

        await (await holder.ChangeSeatsAsync(holding.Id, 1)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(firstEntry.Id)).Status);
        Assert.AreEqual("waiting", (await TestData.GetWaitlistEntryAsync(secondEntry.Id)).Status);
    }

    [TestMethod]
    public async Task Joining_does_not_charge_pass()
    {
        var (_, scheduledClass) = await FullClassAsync();
        var user = await TestData.CreateUserAsync(remainingVisits: 5);

        await user.JoinWaitlistOkAsync(scheduledClass.Id, 2);

        Assert.AreEqual(5, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Rejects_when_enough_seats_are_free()
    {
        var holder = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        await holder.EnrollOkAsync(scheduledClass.Id, 1);

        await (await user.JoinWaitlistAsync(scheduledClass.Id, 2)).ShouldBeConflictAsync("seats-available");
        await (await user.JoinWaitlistAsync(scheduledClass.Id, 3)).ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [TestMethod]
    public async Task Rejects_second_entry_for_same_class()
    {
        var (_, scheduledClass) = await FullClassAsync();
        var user = await TestData.CreateUserAsync();
        await user.JoinWaitlistOkAsync(scheduledClass.Id, 1);

        var response = await user.JoinWaitlistAsync(scheduledClass.Id, 2);

        await response.ShouldBeConflictAsync("already-waiting");
    }

    [TestMethod]
    public async Task Active_enrollment_does_not_prevent_waiting()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        await user.EnrollOkAsync(scheduledClass.Id, 2);

        await user.JoinWaitlistOkAsync(scheduledClass.Id, 1);
    }

    [TestMethod]
    public async Task Rejects_started_and_cancelled_classes()
    {
        var user = await TestData.CreateUserAsync();
        var started = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddMinutes(-1));
        var cancelled = await TestData.CreateClassAsync(isCancelled: true);

        await (await user.JoinWaitlistAsync(started.Id, 1)).ShouldBeConflictAsync("class-started");
        await (await user.JoinWaitlistAsync(cancelled.Id, 1)).ShouldBeConflictAsync("class-cancelled");
    }

    [TestMethod]
    public async Task Joins_even_if_pass_cannot_pay_yet_and_is_promoted_after_renewal()
    {
        var (holder, scheduledClass) = await FullClassAsync();
        var expired = await TestData.CreateUserAsync(validForDays: -1);
        var empty = await TestData.CreateUserAsync(remainingVisits: 0);

        var expiredEntry = await expired.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        await empty.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        await TestData.SetPassAsync(expired.Id, 5, Clock.Today.AddDays(10));

        var holderEnrollment = (await TestData.GetEnrollmentsAsync(scheduledClass.Id)).Single();
        await holder.ChangeSeatsAsync(holderEnrollment.Id, 1);

        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(expiredEntry.Id)).Status);
        Assert.AreEqual(4, (await TestData.GetPassAsync(expired.Id)).RemainingVisits);
        Assert.AreEqual(0, (await TestData.GetPassAsync(empty.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Seats_available_wins_regardless_of_pass()
    {
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        var expired = await TestData.CreateUserAsync(validForDays: -1);

        await (await expired.JoinWaitlistAsync(scheduledClass.Id, 1)).ShouldBeConflictAsync("seats-available");
    }

    [TestMethod]
    public async Task Rejects_request_larger_than_capacity()
    {
        var (_, scheduledClass) = await FullClassAsync(capacity: 2);
        var user = await TestData.CreateUserAsync(remainingVisits: 10);

        await (await user.JoinWaitlistAsync(scheduledClass.Id, 3)).ShouldBeConflictAsync("seats-exceed-capacity");
    }

    [TestMethod]
    public async Task Validates_request()
    {
        var user = await TestData.CreateUserAsync();

        await (await user.JoinWaitlistAsync(long.MaxValue, 1)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await (await user.Client.PostJsonAsync("/enrollments/waitlist", new { classId = 1, seats = 1 })).ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        await (await user.Client.PostJsonAsync("/enrollments/waitlist", new { classId = 1, seats = 0 }, "k")).ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        await (await user.Client.PostJsonAsync("/enrollments/waitlist", "{\"seats\": 1}", "k")).ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        await (await user.Client.PostJsonAsync("/enrollments/waitlist", null, "k")).ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Replay_with_same_key_returns_first_entry()
    {
        var (_, scheduledClass) = await FullClassAsync();
        var user = await TestData.CreateUserAsync();
        var key = Guid.NewGuid().ToString();

        var first = await (await user.JoinWaitlistAsync(scheduledClass.Id, 1, key)).ReadAsync<WaitlistEntryResponse>();
        var replay = await user.JoinWaitlistAsync(scheduledClass.Id, 1, key);

        await replay.ShouldHaveStatusAsync(HttpStatusCode.Created);
        Assert.AreEqual(first!.Id, (await replay.ReadAsync<WaitlistEntryResponse>())!.Id);
        await (await user.JoinWaitlistAsync(scheduledClass.Id, 2, key)).ShouldBeConflictAsync("idempotency-key-reused");
    }

    [TestMethod]
    public async Task Leaving_moves_others_up_and_is_repeatable()
    {
        var (_, scheduledClass) = await FullClassAsync();
        var first = await TestData.CreateUserAsync();
        var second = await TestData.CreateUserAsync();
        var firstEntry = await first.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        Clock.Advance(TimeSpan.FromSeconds(1));
        await second.JoinWaitlistOkAsync(scheduledClass.Id, 1);

        var response = await first.Client.PostJsonAsync($"/enrollments/waitlist/{firstEntry.Id}/cancel", null);
        var repeat = await first.Client.PostJsonAsync($"/enrollments/waitlist/{firstEntry.Id}/cancel", null);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("id", "status");
        Assert.AreEqual("cancelled", json.GetProperty("status").GetString());
        await repeat.ShouldHaveStatusAsync(HttpStatusCode.OK);

        var third = await TestData.CreateUserAsync();
        var thirdEntry = await third.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        Assert.AreEqual(2, thirdEntry.Position);
    }

    [TestMethod]
    public async Task Leaver_does_not_get_released_seat_and_can_rejoin()
    {
        var (holder, scheduledClass) = await FullClassAsync(capacity: 1);
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var entry = await user.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        await (await user.Client.PostJsonAsync($"/enrollments/waitlist/{entry.Id}/cancel", null)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var holderEnrollment = (await TestData.GetEnrollmentsAsync(scheduledClass.Id)).Single();
        await (await holder.CancelAsync(holderEnrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("cancelled", (await TestData.GetWaitlistEntryAsync(entry.Id)).Status);
        Assert.AreEqual(5, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Leaving_promoted_entry_is_rejected()
    {
        var (holder, scheduledClass) = await FullClassAsync(capacity: 1);
        var user = await TestData.CreateUserAsync();
        var entry = await user.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        var holderEnrollment = (await TestData.GetEnrollmentsAsync(scheduledClass.Id)).Single();
        await (await holder.CancelAsync(holderEnrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var response = await user.Client.PostJsonAsync($"/enrollments/waitlist/{entry.Id}/cancel", null);

        await response.ShouldBeConflictAsync("waitlist-promoted");
    }

    [TestMethod]
    public async Task Leaving_returns_404_for_foreign_unknown_and_400_for_non_numeric()
    {
        var (_, scheduledClass) = await FullClassAsync();
        var owner = await TestData.CreateUserAsync();
        var stranger = await TestData.CreateUserAsync();
        var entry = await owner.JoinWaitlistOkAsync(scheduledClass.Id, 1);

        await (await stranger.Client.PostJsonAsync($"/enrollments/waitlist/{entry.Id}/cancel", null)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await (await stranger.Client.PostJsonAsync($"/enrollments/waitlist/{long.MaxValue}/cancel", null)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await (await stranger.Client.PostJsonAsync("/enrollments/waitlist/abc/cancel", null)).ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        Assert.AreEqual("waiting", (await TestData.GetWaitlistEntryAsync(entry.Id)).Status);
    }
}
