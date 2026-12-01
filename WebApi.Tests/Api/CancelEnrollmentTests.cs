using System.Net;
using WebApi.Contracts.Enrollments;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class CancelEnrollmentTests : ApiTestBase
{
    [TestMethod]
    public async Task Refunds_fully_two_hours_or_more_before_start()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(2));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 3);

        var response = await user.CancelAsync(enrollment.Id);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("id", "status", "refundedVisits");
        Assert.AreEqual(enrollment.Id, json.GetProperty("id").GetInt64());
        Assert.AreEqual("cancelled", json.GetProperty("status").GetString());
        Assert.AreEqual(3, json.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(5, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(0, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Frees_seats_without_refund_less_than_two_hours_before_start()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(2));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 3);
        Clock.Advance(TimeSpan.FromSeconds(1));

        var result = await (await user.CancelAsync(enrollment.Id)).ReadAsync<CancelEnrollmentResponse>();

        Assert.AreEqual(0, result!.RefundedVisits);
        Assert.AreEqual(2, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
        Assert.AreEqual(0, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Rejects_started_class_while_enrollment_is_active()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(1));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        Clock.Advance(TimeSpan.FromHours(1));

        var response = await user.CancelAsync(enrollment.Id);

        await response.ShouldBeConflictAsync("class-started");
        Assert.AreEqual("active", (await TestData.GetEnrollmentAsync(enrollment.Id)).Status);
    }

    [TestMethod]
    public async Task Club_cancelled_class_refunds_fully_even_after_start()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 4);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(1));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);
        await TestData.SetClassCancelledAsync(scheduledClass.Id);
        Clock.Advance(TimeSpan.FromHours(3));

        var result = await (await user.CancelAsync(enrollment.Id)).ReadAsync<CancelEnrollmentResponse>();

        Assert.AreEqual(2, result!.RefundedVisits);
        Assert.AreEqual(4, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Repeated_cancel_returns_same_result_without_changes()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddHours(3));
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);
        var first = await (await user.CancelAsync(enrollment.Id)).ReadAsync<CancelEnrollmentResponse>();

        Clock.Advance(TimeSpan.FromHours(4));
        var response = await user.CancelAsync(enrollment.Id);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var second = await response.ReadAsync<CancelEnrollmentResponse>();
        Assert.AreEqual(first!.RefundedVisits, second!.RefundedVisits);
        Assert.AreEqual(2, second.RefundedVisits);
        Assert.AreEqual(5, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Concurrent_cancels_refund_once()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 3);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => user.CancelAsync(enrollment.Id)));

        Assert.IsTrue(responses.All(x => x.StatusCode == HttpStatusCode.OK));
        Assert.AreEqual(5, (await TestData.GetPassAsync(user.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Card_keeps_seats_after_cancel()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);
        await user.Client.GetAsync($"/enrollments/{enrollment.Id}");

        await (await user.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var card = await (await user.Client.GetAsync($"/enrollments/{enrollment.Id}")).ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual("cancelled", card!.Status);
        Assert.AreEqual(2, card.Seats);
    }

    [TestMethod]
    public async Task Returns_404_for_foreign_or_unknown_enrollment()
    {
        var owner = await TestData.CreateUserAsync();
        var stranger = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await owner.EnrollOkAsync(scheduledClass.Id, 1);

        await (await stranger.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await (await stranger.CancelAsync(long.MaxValue)).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        Assert.AreEqual("active", (await TestData.GetEnrollmentAsync(enrollment.Id)).Status);
    }

    [TestMethod]
    public async Task Rejects_non_numeric_id()
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.PostJsonAsync("/enrollments/12x/cancel", null);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Released_seats_go_to_waitlist_in_queue_order()
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 10);
        var firstWaiter = await TestData.CreateUserAsync(remainingVisits: 5);
        var secondWaiter = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        var enrollment = await holder.EnrollOkAsync(scheduledClass.Id, 2);
        var first = await firstWaiter.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var second = await secondWaiter.JoinWaitlistOkAsync(scheduledClass.Id, 1);

        await (await holder.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(first.Id)).Status);
        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(second.Id)).Status);
        Assert.AreEqual(4, (await TestData.GetPassAsync(firstWaiter.Id)).RemainingVisits);
        var enrollments = await TestData.GetEnrollmentsAsync(scheduledClass.Id);
        Assert.AreEqual(2, enrollments.Count(x => x.Status == "active"));
    }

    [TestMethod]
    public async Task Waiter_that_does_not_fit_is_skipped_but_keeps_place()
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 10);
        var bigGroup = await TestData.CreateUserAsync(remainingVisits: 10);
        var single = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        var enrollment = await holder.EnrollOkAsync(scheduledClass.Id, 1);
        await holder.EnrollOkAsync(scheduledClass.Id, 2);
        var big = await bigGroup.JoinWaitlistOkAsync(scheduledClass.Id, 3);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var small = await single.JoinWaitlistOkAsync(scheduledClass.Id, 1);

        await (await holder.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("waiting", (await TestData.GetWaitlistEntryAsync(big.Id)).Status);
        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(small.Id)).Status);
        Assert.AreEqual(3, await TestData.GetActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Waiter_with_unusable_pass_is_skipped()
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 10);
        var expired = await TestData.CreateUserAsync(remainingVisits: 10);
        var next = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        var enrollment = await holder.EnrollOkAsync(scheduledClass.Id, 1);
        var expiredEntry = await expired.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var nextEntry = await next.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        await TestData.SetPassAsync(expired.Id, 10, Clock.Today.AddDays(-1));

        await (await holder.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("waiting", (await TestData.GetWaitlistEntryAsync(expiredEntry.Id)).Status);
        Assert.AreEqual("promoted", (await TestData.GetWaitlistEntryAsync(nextEntry.Id)).Status);
        Assert.AreEqual(10, (await TestData.GetPassAsync(expired.Id)).RemainingVisits);
    }

    [TestMethod]
    public async Task Promoted_enrollment_is_visible_on_waiter_card()
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 10);
        var waiter = await TestData.CreateUserAsync(remainingVisits: 6);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        var waiterOwn = await waiter.EnrollOkAsync(scheduledClass.Id, 1);
        var enrollment = await holder.EnrollOkAsync(scheduledClass.Id, 1);
        await waiter.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        await waiter.Client.GetAsync($"/enrollments/{waiterOwn.Id}");

        await (await holder.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var card = await (await waiter.Client.GetAsync($"/enrollments/{waiterOwn.Id}")).ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual(4, card!.Pass.RemainingVisits);
    }

    [TestMethod]
    public async Task Cancel_on_club_cancelled_class_does_not_promote()
    {
        var holder = await TestData.CreateUserAsync(remainingVisits: 10);
        var waiter = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        var enrollment = await holder.EnrollOkAsync(scheduledClass.Id, 1);
        var entry = await waiter.JoinWaitlistOkAsync(scheduledClass.Id, 1);
        await TestData.SetClassCancelledAsync(scheduledClass.Id);

        await (await holder.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.AreEqual("waiting", (await TestData.GetWaitlistEntryAsync(entry.Id)).Status);
    }

    [TestMethod]
    public async Task Crossed_cancellations_promote_each_other()
    {
        for (var round = 0; round < 10; round++)
        {
            var first = await TestData.CreateUserAsync(remainingVisits: 10);
            var second = await TestData.CreateUserAsync(remainingVisits: 10);
            var firstClass = await TestData.CreateClassAsync(capacity: 1);
            var secondClass = await TestData.CreateClassAsync(capacity: 1);
            var firstEnrollment = await first.EnrollOkAsync(firstClass.Id, 1);
            var secondEnrollment = await second.EnrollOkAsync(secondClass.Id, 1);
            await first.JoinWaitlistOkAsync(secondClass.Id, 1);
            await second.JoinWaitlistOkAsync(firstClass.Id, 1);

            var responses = await Task.WhenAll(first.CancelAsync(firstEnrollment.Id), second.CancelAsync(secondEnrollment.Id));

            foreach (var response in responses)
            {
                await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
            }

            Assert.AreEqual(second.Id, (await TestData.GetEnrollmentsAsync(firstClass.Id)).Single(x => x.Status == "active").UserId);
            Assert.AreEqual(first.Id, (await TestData.GetEnrollmentsAsync(secondClass.Id)).Single(x => x.Status == "active").UserId);
            Assert.AreEqual(9, (await TestData.GetPassAsync(first.Id)).RemainingVisits);
            Assert.AreEqual(9, (await TestData.GetPassAsync(second.Id)).RemainingVisits);
        }
    }
}
