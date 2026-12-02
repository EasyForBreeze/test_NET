using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Services.Waitlist;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Services;

[TestClass]
public class WaitlistPromoterTests : ApiTestBase
{
    private static async Task<WaitlistEntry> WaitAsync(long userId, long classId, int seats)
    {
        return await TestData.WithDbAsync(async dbContext =>
        {
            var entry = new WaitlistEntry
            {
                UserId = userId,
                ClassId = classId,
                Seats = seats,
                Status = WaitlistStatuses.Waiting,
                CreatedAt = Clock.UtcNow
            };

            dbContext.WaitlistEntries.Add(entry);
            await dbContext.SaveChangesAsync();
            return entry;
        });
    }

    private static async Task<T> PromoteAndInspectAsync<T>(
        long classId,
        long releasingUserId,
        Func<IUnitOfWork, IReadOnlyList<Enrollment>, Task<T>> inspect)
    {
        using var scope = TestHost.Factory.Services.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var promoter = scope.ServiceProvider.GetRequiredService<WaitlistPromoter>();

        await using var transaction = await unitOfWork.DbContext.Database.BeginTransactionAsync();
        var scheduledClass = await unitOfWork.Class.GetForUpdateAsync(classId);
        var queue = await promoter.LockAsync(scheduledClass!, releasingUserId, 0, 0, Clock.Today, CancellationToken.None);
        var promoted = await promoter.PromoteAsync(scheduledClass!, queue, Clock.UtcNow, CancellationToken.None);
        var result = await inspect(unitOfWork, promoted);
        await transaction.RollbackAsync();

        return result;
    }

    [TestMethod]
    public async Task Promotes_in_queue_order_skipping_those_who_do_not_fit_or_cannot_pay()
    {
        var holder = await TestData.CreateUserAsync();
        var tooBig = await TestData.CreateUserAsync();
        var expired = await TestData.CreateUserAsync(validForDays: -1);
        var exhausted = await TestData.CreateUserAsync(remainingVisits: 0);
        var firstFit = await TestData.CreateUserAsync(remainingVisits: 5);
        var pair = await TestData.CreateUserAsync();
        var lastFit = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, 1);

        await WaitAsync(tooBig.Id, scheduledClass.Id, 3);
        await WaitAsync(expired.Id, scheduledClass.Id, 1);
        await WaitAsync(exhausted.Id, scheduledClass.Id, 1);
        await WaitAsync(firstFit.Id, scheduledClass.Id, 1);
        await WaitAsync(pair.Id, scheduledClass.Id, 2);
        await WaitAsync(lastFit.Id, scheduledClass.Id, 1);

        var (promotedUsers, statuses, passes, activeSeats) = await PromoteAndInspectAsync(
            scheduledClass.Id, holder.Id,
            async (unitOfWork, promoted) => (
                promoted.Select(x => x.UserId).ToArray(),
                await unitOfWork.Waitlist.Query()
                    .Where(x => x.ClassId == scheduledClass.Id)
                    .ToDictionaryAsync(x => x.UserId, x => x.Status),
                await unitOfWork.Pass.Query()
                    .AsNoTracking()
                    .Where(x => x.UserId == firstFit.Id || x.UserId == lastFit.Id || x.UserId == expired.Id)
                    .ToDictionaryAsync(x => x.UserId, x => x.RemainingVisits),
                await unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id)));

        CollectionAssert.AreEqual(new[] { firstFit.Id, lastFit.Id }, promotedUsers);
        Assert.AreEqual(WaitlistStatuses.Promoted, statuses[firstFit.Id]);
        Assert.AreEqual(WaitlistStatuses.Promoted, statuses[lastFit.Id]);
        Assert.AreEqual(WaitlistStatuses.Waiting, statuses[tooBig.Id]);
        Assert.AreEqual(WaitlistStatuses.Waiting, statuses[expired.Id]);
        Assert.AreEqual(WaitlistStatuses.Waiting, statuses[exhausted.Id]);
        Assert.AreEqual(WaitlistStatuses.Waiting, statuses[pair.Id]);
        Assert.AreEqual(4, passes[firstFit.Id]);
        Assert.AreEqual(4, passes[lastFit.Id]);
        Assert.AreEqual(20, passes[expired.Id]);
        Assert.AreEqual(3, activeSeats);
    }

    [TestMethod]
    public async Task Does_nothing_without_free_seats_or_waiters()
    {
        var holder = await TestData.CreateUserAsync();
        var waiter = await TestData.CreateUserAsync();
        var fullClass = await TestData.CreateClassAsync(capacity: 2);
        var emptyQueueClass = await TestData.CreateClassAsync(capacity: 2);
        await TestData.CreateEnrollmentAsync(holder.Id, fullClass.Id, 2);
        var entry = await WaitAsync(waiter.Id, fullClass.Id, 1);

        var fromFull = await PromoteAndInspectAsync(fullClass.Id, holder.Id, async (unitOfWork, promoted) =>
            (promoted.Count, (await unitOfWork.Waitlist.FindReadOnlyAsync(entry.Id))!.Status));
        var fromEmpty = await PromoteAndInspectAsync(emptyQueueClass.Id, holder.Id, (_, promoted) => Task.FromResult(promoted.Count));

        Assert.AreEqual((0, WaitlistStatuses.Waiting), fromFull);
        Assert.AreEqual(0, fromEmpty);
    }
}
