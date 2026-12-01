using System.Net;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class ConcurrencyTests : ApiTestBase
{
    private const int InitialVisits = 20;

    [TestMethod]
    public async Task Mixed_operations_keep_capacity_balance_and_single_charge()
    {
        const int capacity = 4;
        var scheduledClass = await TestData.CreateClassAsync(capacity: capacity);
        var holders = await CreateUsersAsync(capacity);
        var waiters = await CreateUsersAsync(4);
        var newcomers = await CreateUsersAsync(4);
        var joiners = await CreateUsersAsync(3);

        var holdings = new List<long>();

        foreach (var holder in holders)
        {
            holdings.Add((await holder.EnrollOkAsync(scheduledClass.Id, 1)).Id);
        }

        var waitEntries = new List<long>();

        foreach (var waiter in waiters)
        {
            waitEntries.Add((await waiter.JoinWaitlistOkAsync(scheduledClass.Id, 1)).Id);
        }

        var operations = new List<Task<HttpResponseMessage>>();
        operations.AddRange(holders.Select((holder, i) => holder.CancelAsync(holdings[i])));
        operations.AddRange(newcomers.Select(user => user.EnrollAsync(scheduledClass.Id, 1)));
        operations.AddRange(joiners.Select(user => user.JoinWaitlistAsync(scheduledClass.Id, 1)));
        operations.Add(waiters[0].Client.PostJsonAsync($"/enrollments/waitlist/{waitEntries[0]}/cancel", null));
        operations.Add(waiters[1].Client.PostJsonAsync($"/enrollments/waitlist/{waitEntries[1]}/cancel", null));

        var responses = await Task.WhenAll(operations);

        Assert.IsTrue(responses.All(x => (int)x.StatusCode is 200 or 201 or 409), string.Join(", ", responses.Select(x => (int)x.StatusCode)));
        Assert.IsTrue(await TestData.GetActiveSeatsAsync(scheduledClass.Id) <= capacity);

        var enrollments = await TestData.GetEnrollmentsAsync(scheduledClass.Id);

        foreach (var user in holders.Concat(waiters).Concat(newcomers).Concat(joiners))
        {
            var pass = await TestData.GetPassAsync(user.Id);
            var charged = enrollments
                .Where(x => x.UserId == user.Id)
                .Sum(x => x.Status == "active" ? x.Seats : x.Seats - (x.RefundedVisits ?? 0));

            Assert.IsTrue(pass.RemainingVisits >= 0);
            Assert.AreEqual(InitialVisits - charged, pass.RemainingVisits, $"user {user.Id}");
        }

        foreach (var entryId in waitEntries)
        {
            var entry = await TestData.GetWaitlistEntryAsync(entryId);

            if (entry.Status == "promoted")
            {
                var promoted = enrollments.Single(x => x.Id == entry.EnrollmentId);
                Assert.AreEqual(entry.UserId, promoted.UserId);
                Assert.AreEqual(entry.Seats, promoted.Seats);
            }
            else
            {
                Assert.IsNull(entry.EnrollmentId);
            }
        }
    }

    private static async Task<List<TestUser>> CreateUsersAsync(int count)
    {
        var users = new List<TestUser>();

        for (var i = 0; i < count; i++)
        {
            users.Add(await TestData.CreateUserAsync(remainingVisits: InitialVisits));
        }

        return users;
    }
}
