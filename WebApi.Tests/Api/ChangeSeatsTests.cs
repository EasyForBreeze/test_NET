using System.Net;
using WebApi.Contracts.Enrollments;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class ChangeSeatsTests : ApiTestBase
{
    [TestMethod]
    public async Task Concurrent_changes_return_each_operations_seats_and_balance()
    {
        const int visits = 25;
        var user = await TestData.CreateUserAsync(remainingVisits: visits);
        var scheduledClass = await TestData.CreateClassAsync(capacity: visits);
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);

        await Task.WhenAll(Enumerable.Range(1, visits).Select(async seats =>
        {
            var response = await user.ChangeSeatsAsync(enrollment.Id, seats);
            await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
            var card = await response.ReadAsync<EnrollmentCardResponse>();
            Assert.AreEqual(seats, card!.Seats);
            Assert.AreEqual(visits - seats, card.Pass.RemainingVisits);
        }));
    }

    [TestMethod]
    public async Task Increase_charges_difference_and_returns_full_card()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);

        var response = await user.ChangeSeatsAsync(enrollment.Id, 4);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("id", "status", "seats", "createdAt", "class", "pass");
        json.GetProperty("class").ShouldHaveExactly("id", "title", "startsAt", "durationMinutes", "isCancelled", "room");
        json.GetProperty("class").GetProperty("room").ShouldHaveExactly("id", "name");
        json.GetProperty("pass").ShouldHaveExactly("remainingVisits", "validUntil");
        Assert.AreEqual(4, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(6, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(6, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(4, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Decrease_refunds_difference_even_with_expired_and_empty_pass()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 3);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 3);
        await TestData.SetPassAsync(user.Id, 0, Clock.Today.AddDays(-5));

        var response = await user.ChangeSeatsAsync(enrollment.Id, 1);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var card = await response.ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual(1, card!.Seats);
        Assert.AreEqual(2, card.Pass.RemainingVisits);
        Assert.AreEqual(1, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Decrease_within_two_hours_still_refunds_difference()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 3);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddMinutes(30));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 3);

        await (await user.ChangeSeatsAsync(enrollment.Id, 2)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual(1, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Same_seats_returns_card_without_changes()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);

        var response = await user.ChangeSeatsAsync(enrollment.Id, 2);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        Assert.AreEqual(3, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Same_seats_still_checks_class_state()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(1));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);
        Clock.Advance(TimeSpan.FromHours(1));

        var response = await user.ChangeSeatsAsync(enrollment.Id, 2);

        await response.ShouldBeConflictAsync("class-started");
    }

    [TestMethod]
    public async Task Increase_rejected_when_capacity_exceeded()
    {
        var other = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 4);
        await TestData.CreateEnrollmentAsync(other.Id, scheduledClass.Id, 2);
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);

        var response = await user.ChangeSeatsAsync(enrollment.Id, 3);

        await response.ShouldBeConflictAsync("capacity-exceeded");
        Assert.AreEqual(9, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(1, (await TestData.GetEnrollmentAsync(enrollment.Id)).Seats);
    }

    [TestMethod]
    public async Task Increase_rejected_when_pass_exhausted()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 2);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);

        var response = await user.ChangeSeatsAsync(enrollment.Id, 3);

        await response.ShouldBeConflictAsync("pass-exhausted");
    }

    [TestMethod]
    public async Task Increase_rejected_when_pass_expired()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        await TestData.SetPassAsync(user.Id, 9, Clock.Today.AddDays(-1));

        var response = await user.ChangeSeatsAsync(enrollment.Id, 2);

        await response.ShouldBeConflictAsync("pass-expired");
    }

    [TestMethod]
    public async Task Rejects_cancelled_enrollment()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        await (await user.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var response = await user.ChangeSeatsAsync(enrollment.Id, 2);

        await response.ShouldBeConflictAsync("enrollment-cancelled");
    }

    [TestMethod]
    public async Task Rejects_enrollment_on_cancelled_class()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);
        await TestData.SetClassCancelledAsync(scheduledClass.Id);

        var response = await user.ChangeSeatsAsync(enrollment.Id, 1);

        await response.ShouldBeConflictAsync("class-cancelled");
    }

    [TestMethod]
    public async Task Returns_404_for_foreign_or_unknown_enrollment()
    {
        var owner = await TestData.CreateUserAsync();
        var stranger = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await owner.EnrollOkAsync(scheduledClass.Id, 1);

        await (await stranger.ChangeSeatsAsync(enrollment.Id, 2)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await (await stranger.ChangeSeatsAsync(long.MaxValue, 2)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
    }

    [TestMethod]
    [DataRow("{\"seats\": 0}")]
    [DataRow("{}")]
    [DataRow("{\"seats\": \"two\"}")]
    [DataRow("")]
    [DataRow(null)]
    public async Task Rejects_invalid_body(string? body)
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);

        var response = await user.Client.PostJsonAsync($"/enrollments/{enrollment.Id}/seats", body);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Rejects_non_numeric_id()
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.PostJsonAsync("/enrollments/abc/seats", new { seats = 1 });

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Decrease_hands_released_seats_to_waitlist()
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 10);
        var waiter = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        var enrollment = await holder.EnrollOkAsync(scheduledClass.Id, 3);
        var entry = await waiter.JoinWaitlistOkAsync(scheduledClass.Id, 2);

        await (await holder.ChangeSeatsAsync(enrollment.Id, 1)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(entry.Id)).Status);
        Assert.AreEqual(3, (await TestData.GetPassAsync(waiter.Id)).RemainingVisits);
        Assert.AreEqual(3, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }
}
