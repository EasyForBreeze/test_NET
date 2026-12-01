using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Contracts.Enrollments;
using WebApi.Services.Idempotency;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Services;

[TestClass]
public class IdempotencyCleanupTests : ApiTestBase
{
    public static IdempotencyRecord Record(long userId, string keyHash, DateTime createdAt)
    {
        return new IdempotencyRecord
        {
            UserId = userId,
            Scope = "enrollment",
            KeyHash = keyHash,
            RequestHash = "REQ",
            ResponseBody = "{\"id\":1}",
            CreatedAt = createdAt
        };
    }

    [TestMethod]
    public async Task Deletes_records_older_than_retention_and_keeps_fresh_ones()
    {
        var user = await TestData.CreateUserAsync();
        var retention = TestHost.Factory.Services.GetRequiredService<IdempotencyOptions>().Retention;

        await TestData.WithDbAsync(async dbContext =>
        {
            dbContext.IdempotencyRecords.Add(Record(user.Id, "EXPIRED", Clock.UtcNow - retention - TimeSpan.FromMinutes(1)));
            dbContext.IdempotencyRecords.Add(Record(user.Id, "FRESH", Clock.UtcNow - retention + TimeSpan.FromMinutes(1)));
            await dbContext.SaveChangesAsync();
        });

        var deleted = await TestHost.Factory.Services.GetRequiredService<IdempotencyCleanup>().CleanupAsync(CancellationToken.None);

        var left = await TestData.WithDbAsync(dbContext => dbContext.IdempotencyRecords
            .Where(x => x.UserId == user.Id)
            .Select(x => x.KeyHash)
            .ToListAsync());

        Assert.IsTrue(deleted >= 1);
        CollectionAssert.AreEqual(new[] { "FRESH" }, left);
    }

    [TestMethod]
    public async Task Replay_after_retention_creates_new_enrollment()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(startsAt: Clock.UtcNow.AddDays(10));
        var key = Guid.NewGuid().ToString();

        var first = await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ReadAsync<EnrollmentResponse>();
        var age = TestHost.Factory.Services.GetRequiredService<IdempotencyOptions>().Retention + TimeSpan.FromMinutes(1);
        await TestData.WithDbAsync(dbContext => dbContext.IdempotencyRecords
            .Where(x => x.UserId == user.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.CreatedAt, r => r.CreatedAt - age)));
        await TestHost.Factory.Services.GetRequiredService<IdempotencyCleanup>().CleanupAsync(CancellationToken.None);

        var second = await (await user.EnrollAsync(scheduledClass.Id, 1, key)).ReadAsync<EnrollmentResponse>();

        Assert.AreNotEqual(first!.Id, second!.Id);
    }
}
