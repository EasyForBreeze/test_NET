using System.Net;
using Microsoft.EntityFrameworkCore;
using WebApi.Contracts.Enrollments;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class EnrollmentCardTests : ApiTestBase
{
    [TestMethod]
    public async Task Returns_enrollment_with_class_room_and_pass()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 7, validForDays: 40);
        var room = await TestData.CreateRoomAsync();
        var scheduledClass = await TestData.CreateClassAsync(room.Id, title: "Yoga", durationMinutes: 90);
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 2);

        var response = await user.Client.GetAsync($"/enrollments/{enrollment.Id}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("id", "status", "seats", "createdAt", "class", "pass");
        Assert.AreEqual(Clock.Today.AddDays(40).ToString("yyyy-MM-dd"), json.GetProperty("pass").GetProperty("validUntil").GetString());

        var card = await response.ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual(enrollment.Id, card!.Id);
        Assert.AreEqual("active", card.Status);
        Assert.AreEqual(2, card.Seats);
        Assert.AreEqual(enrollment.CreatedAt, card.CreatedAt);
        Assert.AreEqual(scheduledClass.Id, card.Class.Id);
        Assert.AreEqual("Yoga", card.Class.Title);
        Assert.AreEqual(90, card.Class.DurationMinutes);
        Assert.IsFalse(card.Class.IsCancelled);
        Assert.AreEqual(room.Id, card.Class.Room.Id);
        Assert.AreEqual(room.Name, card.Class.Room.Name);
        Assert.AreEqual(5, card.Pass.RemainingVisits);
    }

    [TestMethod]
    public async Task Returns_enrollment_on_club_cancelled_class()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        await TestData.SetClassCancelledAsync(scheduledClass.Id);

        var response = await user.Client.GetAsync($"/enrollments/{enrollment.Id}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var card = await response.ReadAsync<EnrollmentCardResponse>();
        Assert.IsTrue(card!.Class.IsCancelled);
    }

    [TestMethod]
    public async Task Returns_404_for_foreign_or_unknown_enrollment()
    {
        var owner = await TestData.CreateUserAsync();
        var stranger = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await owner.EnrollOkAsync(scheduledClass.Id, 1);
        await owner.Client.GetAsync($"/enrollments/{enrollment.Id}");

        await (await stranger.Client.GetAsync($"/enrollments/{enrollment.Id}")).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await (await stranger.Client.GetAsync($"/enrollments/{long.MaxValue}")).ShouldHaveStatusAsync(HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task Rejects_non_numeric_id()
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.GetAsync("/enrollments/abc");

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Card_reflects_current_state_of_class_enrollment_and_pass()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(title: "Before");
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        await user.Client.GetAsync($"/enrollments/{enrollment.Id}");

        await TestData.WithDbAsync(dbContext => dbContext.Classes
            .Where(x => x.Id == scheduledClass.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(c => c.Title, "After")));
        await TestData.SetPassAsync(user.Id, 42, Clock.Today.AddDays(5));
        await (await user.CancelAsync(enrollment.Id)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var card = await (await user.Client.GetAsync($"/enrollments/{enrollment.Id}")).ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual("After", card!.Class.Title);
        Assert.AreEqual("cancelled", card.Status);
        Assert.AreEqual(43, card.Pass.RemainingVisits);
        Assert.AreEqual(Clock.Today.AddDays(5), card.Pass.ValidUntil);
    }

    [TestMethod]
    public async Task Card_shows_fresh_pass_after_another_enrollment()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        var before = await (await user.Client.GetAsync($"/enrollments/{enrollment.Id}")).ReadAsync<EnrollmentCardResponse>();

        await user.EnrollOkAsync(scheduledClass.Id, 3);

        var after = await (await user.Client.GetAsync($"/enrollments/{enrollment.Id}")).ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual(9, before!.Pass.RemainingVisits);
        Assert.AreEqual(6, after!.Pass.RemainingVisits);
    }

    [TestMethod]
    public async Task Card_shows_new_seats_after_change()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await user.EnrollOkAsync(scheduledClass.Id, 1);
        await user.Client.GetAsync($"/enrollments/{enrollment.Id}");

        await (await user.ChangeSeatsAsync(enrollment.Id, 3)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        var card = await (await user.Client.GetAsync($"/enrollments/{enrollment.Id}")).ReadAsync<EnrollmentCardResponse>();
        Assert.AreEqual(3, card!.Seats);
        Assert.AreEqual(7, card.Pass.RemainingVisits);
    }
}
