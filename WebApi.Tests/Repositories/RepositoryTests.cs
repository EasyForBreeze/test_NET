using DataAccessLayer.Entities;
using DataAccessLayer.Models;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WebApi.Tests.Infrastructure;
using WebApi.Tests.Services;

namespace WebApi.Tests.Repositories;

[TestClass]
public class RepositoryTests : ApiTestBase
{
    private static async Task<T> WithUnitOfWorkAsync<T>(Func<IUnitOfWork, Task<T>> action)
    {
        using var scope = TestHost.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IUnitOfWork>());
    }

    private static async Task<T> InTransactionAsync<T>(Func<IUnitOfWork, Task<T>> action)
    {
        return await WithUnitOfWorkAsync(async unitOfWork =>
        {
            await using var transaction = await unitOfWork.DbContext.Database.BeginTransactionAsync();
            var result = await action(unitOfWork);
            await transaction.RollbackAsync();
            return result;
        });
    }

    [TestMethod]
    public async Task Class_GetForUpdate_returns_cancelled_class_and_null_for_unknown()
    {
        var scheduledClass = await TestData.CreateClassAsync(isCancelled: true);

        var (found, missing) = await InTransactionAsync(async unitOfWork => (
            await unitOfWork.Class.GetForUpdateAsync(scheduledClass.Id),
            await unitOfWork.Class.GetForUpdateAsync(long.MaxValue)));

        Assert.IsNotNull(found);
        Assert.IsTrue(found.IsCancelled);
        Assert.IsNull(missing);
    }

    [TestMethod]
    public async Task Class_GetForUpdate_blocks_second_transaction_until_first_ends()
    {
        var scheduledClass = await TestData.CreateClassAsync();

        using var firstScope = TestHost.Factory.Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await using var firstTransaction = await first.DbContext.Database.BeginTransactionAsync();
        await first.Class.GetForUpdateAsync(scheduledClass.Id);

        var second = WithUnitOfWorkAsync(async unitOfWork =>
        {
            await using var transaction = await unitOfWork.DbContext.Database.BeginTransactionAsync();
            return await unitOfWork.Class.GetForUpdateAsync(scheduledClass.Id);
        });

        await Task.Delay(300);
        Assert.IsFalse(second.IsCompleted);

        await firstTransaction.CommitAsync();
        Assert.IsNotNull(await second);
    }

    [TestMethod]
    public async Task Class_GetSchedule_applies_period_room_cursor_and_sums()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        var early = await TestData.CreateClassAsync(room.Id, day.AddHours(8), capacity: 6);
        var tieA = await TestData.CreateClassAsync(room.Id, day.AddHours(9));
        var tieB = await TestData.CreateClassAsync(room.Id, day.AddHours(9));
        await TestData.CreateClassAsync(room.Id, day.AddHours(10), isCancelled: true);
        await TestData.CreateEnrollmentAsync(user.Id, early.Id, 2);
        await TestData.CreateEnrollmentAsync(user.Id, early.Id, 1, "cancelled");

        var rows = await WithUnitOfWorkAsync(unitOfWork => unitOfWork.Class.GetScheduleAsync(
            new ScheduleFilter(day, day.AddDays(1), room.Id, null, 10), user.Id));
        var afterTie = await WithUnitOfWorkAsync(unitOfWork => unitOfWork.Class.GetScheduleAsync(
            new ScheduleFilter(day, day.AddDays(1), room.Id, new ScheduleCursor(tieA.StartsAt, tieA.Id), 10), user.Id));

        CollectionAssert.AreEqual(new[] { early.Id, tieA.Id, tieB.Id }, rows.Select(x => x.ClassId).ToArray());
        Assert.AreEqual(2, rows[0].BookedSeats);
        Assert.AreEqual(2, rows[0].MySeats);
        Assert.AreEqual(room.Name, rows[0].RoomName);
        CollectionAssert.AreEqual(new[] { tieB.Id }, afterTie.Select(x => x.ClassId).ToArray());
    }

    [TestMethod]
    public async Task Class_GetRoomLoad_groups_by_utc_day_and_excludes_cancelled()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        var late = await TestData.CreateClassAsync(room.Id, day.AddHours(23).AddMinutes(30), capacity: 8);
        await TestData.CreateClassAsync(room.Id, day.AddDays(1).AddMinutes(10), capacity: 4);
        await TestData.CreateClassAsync(room.Id, day.AddHours(5), capacity: 50, isCancelled: true);
        await TestData.CreateEnrollmentAsync(user.Id, late.Id, 3);

        var rows = await WithUnitOfWorkAsync(unitOfWork =>
            unitOfWork.Class.GetRoomLoadAsync(DateOnly.FromDateTime(day), DateOnly.FromDateTime(day.AddDays(1)), room.Id));

        Assert.AreEqual(2, rows.Count);
        Assert.AreEqual(DateOnly.FromDateTime(day), rows[0].Date);
        Assert.AreEqual((1, 8, 3), (rows[0].ClassesCount, rows[0].TotalCapacity, rows[0].BookedSeats));
        Assert.AreEqual(DateOnly.FromDateTime(day.AddDays(1)), rows[1].Date);
        Assert.AreEqual(0, rows[1].BookedSeats);
    }

    [TestMethod]
    public async Task Enrollment_GetCard_joins_cancelled_class_room_and_pass_of_owner_only()
    {
        var owner = await TestData.CreateUserAsync(remainingVisits: 7);
        var stranger = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var scheduledClass = await TestData.CreateClassAsync(room.Id, isCancelled: true, title: "Boxing");
        var enrollment = await TestData.CreateEnrollmentAsync(owner.Id, scheduledClass.Id, 2);

        var (found, foreign, missing) = await WithUnitOfWorkAsync(async unitOfWork => (
            await unitOfWork.Enrollment.GetCardAsync(enrollment.Id, owner.Id),
            await unitOfWork.Enrollment.GetCardAsync(enrollment.Id, stranger.Id),
            await unitOfWork.Enrollment.GetCardAsync(long.MaxValue, owner.Id)));

        Assert.IsNotNull(found);
        Assert.AreEqual((2, "active"), (found.Seats, found.Status));
        Assert.AreEqual((scheduledClass.Id, "Boxing", true), (found.ClassId, found.ClassTitle, found.ClassIsCancelled));
        Assert.AreEqual((room.Id, room.Name), (found.RoomId, found.RoomName));
        Assert.AreEqual(7, found.PassRemainingVisits);
        Assert.IsNull(foreign);
        Assert.IsNull(missing);
    }

    [TestMethod]
    public async Task Enrollment_reads_and_active_seats()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var active = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, 2);
        await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, 3);
        await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, 4, "cancelled");

        var (seats, readOnly, locked, none) = await InTransactionAsync(async unitOfWork => (
            await unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id),
            await unitOfWork.Enrollment.FindReadOnlyAsync(active.Id),
            await unitOfWork.Enrollment.GetForUpdateAsync(active.Id),
            await unitOfWork.Enrollment.GetActiveSeatsAsync(long.MaxValue)));

        Assert.AreEqual(5, seats);
        Assert.AreEqual(0, none);
        Assert.AreEqual(2, readOnly!.Seats);
        Assert.AreEqual(active.Id, locked!.Id);
    }

    [TestMethod]
    public async Task Pass_reads_by_user()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 13);

        var (locked, missing) = await InTransactionAsync(async unitOfWork => (
            await unitOfWork.Pass.GetByUserForUpdateAsync(user.Id),
            await unitOfWork.Pass.GetByUserForUpdateAsync(long.MaxValue)));

        Assert.AreEqual(13, locked!.RemainingVisits);
        Assert.IsNull(missing);
    }

    [TestMethod]
    public async Task Pass_GetByUsersForUpdate_locks_in_user_order()
    {
        var low = await TestData.CreateUserAsync(remainingVisits: 1);
        var high = await TestData.CreateUserAsync(remainingVisits: 2);

        Assert.AreEqual(0, (await InTransactionAsync(unitOfWork => unitOfWork.Pass.GetByUsersForUpdateAsync([]))).Count);

        using var firstScope = TestHost.Factory.Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await using var firstTransaction = await first.DbContext.Database.BeginTransactionAsync();
        await first.Pass.GetByUserForUpdateAsync(high.Id);

        var second = WithUnitOfWorkAsync(async unitOfWork =>
        {
            await using var transaction = await unitOfWork.DbContext.Database.BeginTransactionAsync();
            return await unitOfWork.Pass.GetByUsersForUpdateAsync([high.Id, low.Id, high.Id]);
        });

        await Task.Delay(300);
        Assert.IsFalse(second.IsCompleted);

        var lowIsHeld = await WithUnitOfWorkAsync(async unitOfWork =>
        {
            await using var transaction = await unitOfWork.DbContext.Database.BeginTransactionAsync();

            try
            {
                await unitOfWork.DbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM passes WHERE user_id = {low.Id} FOR NO KEY UPDATE NOWAIT");
                return false;
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
            {
                return true;
            }
        });

        Assert.IsTrue(lowIsHeld, "the lower user_id must be locked before waiting for the higher one");

        await firstTransaction.CommitAsync();
        var passes = await second;

        CollectionAssert.AreEqual(new[] { low.Id, high.Id }, passes.Select(x => x.UserId).ToArray());
    }

    [TestMethod]
    public async Task Pass_is_unique_per_user()
    {
        var user = await TestData.CreateUserAsync();

        await Assert.ThrowsExceptionAsync<DbUpdateException>(() => TestData.WithDbAsync(async dbContext =>
        {
            dbContext.Passes.Add(new Pass { UserId = user.Id, RemainingVisits = 5, ValidUntil = Clock.Today });
            await dbContext.SaveChangesAsync();
        }));
    }

    [TestMethod]
    public async Task Pass_cannot_go_negative()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 1);

        await Assert.ThrowsExceptionAsync<DbUpdateException>(() => TestData.WithDbAsync(async dbContext =>
        {
            var pass = await dbContext.Passes.SingleAsync(x => x.UserId == user.Id);
            pass.RemainingVisits = -1;
            await dbContext.SaveChangesAsync();
        }));
    }

    private static async Task<WaitlistEntry> AddWaitlistEntryAsync(long userId, long classId, int seats, string status, DateTime createdAt)
    {
        return await TestData.WithDbAsync(async dbContext =>
        {
            var entry = new WaitlistEntry { UserId = userId, ClassId = classId, Seats = seats, Status = status, CreatedAt = createdAt };
            dbContext.WaitlistEntries.Add(entry);
            await dbContext.SaveChangesAsync();
            return entry;
        });
    }

    [TestMethod]
    public async Task Waitlist_queue_position_and_waiting_check()
    {
        var first = await TestData.CreateUserAsync();
        var second = await TestData.CreateUserAsync();
        var third = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();

        var cancelled = await AddWaitlistEntryAsync(third.Id, scheduledClass.Id, 1, "cancelled", Clock.UtcNow);
        var firstEntry = await AddWaitlistEntryAsync(first.Id, scheduledClass.Id, 2, "waiting", Clock.UtcNow.AddMinutes(2));
        var secondEntry = await AddWaitlistEntryAsync(second.Id, scheduledClass.Id, 1, "waiting", Clock.UtcNow.AddMinutes(1));

        var (queue, position, waiting, notWaiting, single, readOnly) = await InTransactionAsync(async unitOfWork => (
            await unitOfWork.Waitlist.GetWaitingForUpdateAsync(scheduledClass.Id),
            await unitOfWork.Waitlist.GetPositionAsync(secondEntry),
            await unitOfWork.Waitlist.IsWaitingAsync(first.Id, scheduledClass.Id),
            await unitOfWork.Waitlist.IsWaitingAsync(third.Id, scheduledClass.Id),
            await unitOfWork.Waitlist.GetForUpdateAsync(cancelled.Id),
            await unitOfWork.Waitlist.FindReadOnlyAsync(firstEntry.Id)));

        CollectionAssert.AreEqual(new[] { firstEntry.Id, secondEntry.Id }, queue.Select(x => x.Id).ToArray());
        Assert.AreEqual(2, position);
        Assert.IsTrue(waiting);
        Assert.IsFalse(notWaiting);
        Assert.AreEqual("cancelled", single!.Status);
        Assert.AreEqual(2, readOnly!.Seats);
    }

    [TestMethod]
    public async Task Waitlist_allows_only_one_waiting_entry_per_user_and_class()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();

        await Assert.ThrowsExceptionAsync<DbUpdateException>(() => TestData.WithDbAsync(async dbContext =>
        {
            dbContext.WaitlistEntries.Add(new WaitlistEntry { UserId = user.Id, ClassId = scheduledClass.Id, Seats = 1, Status = "waiting", CreatedAt = Clock.UtcNow });
            dbContext.WaitlistEntries.Add(new WaitlistEntry { UserId = user.Id, ClassId = scheduledClass.Id, Seats = 2, Status = "waiting", CreatedAt = Clock.UtcNow });
            await dbContext.SaveChangesAsync();
        }));
    }

    [TestMethod]
    public async Task Idempotency_find_and_lock()
    {
        var user = await TestData.CreateUserAsync();

        await TestData.WithDbAsync(async dbContext =>
        {
            dbContext.IdempotencyRecords.Add(new IdempotencyRecord
            {
                UserId = user.Id,
                Scope = "enrollment",
                KeyHash = "HASH",
                RequestHash = "REQ",
                ResponseBody = "{\"id\":1}",
                CreatedAt = Clock.UtcNow
            });
            await dbContext.SaveChangesAsync();
        });

        var (found, otherScope) = await InTransactionAsync(async unitOfWork =>
        {
            await unitOfWork.Idempotency.AcquireLockAsync(42);
            return (
                await unitOfWork.Idempotency.FindAsync(user.Id, "enrollment", "HASH"),
                await unitOfWork.Idempotency.FindAsync(user.Id, "waitlist", "HASH"));
        });

        Assert.AreEqual("REQ", found!.RequestHash);
        Assert.IsNull(otherScope);
    }

    [TestMethod]
    public async Task Idempotency_deletes_records_created_before_cutoff_in_batches()
    {
        var user = await TestData.CreateUserAsync();
        var old = Clock.UtcNow.AddDays(-30);

        var deleted = await InTransactionAsync(async unitOfWork =>
        {
            for (var i = 0; i < 3; i++)
            {
                await unitOfWork.Idempotency.CreateAsync(IdempotencyCleanupTests.Record(user.Id, $"OLD{i}", old));
            }

            await unitOfWork.Idempotency.CreateAsync(IdempotencyCleanupTests.Record(user.Id, "FRESH", Clock.UtcNow));
            await unitOfWork.SaveChangesAsync();

            var cutoff = old.AddDays(1);

            return (
                First: await unitOfWork.Idempotency.DeleteCreatedBeforeAsync(cutoff, 2),
                Second: await unitOfWork.Idempotency.DeleteCreatedBeforeAsync(cutoff, 2),
                Fresh: await unitOfWork.Idempotency.FindAsync(user.Id, "enrollment", "FRESH"));
        });

        Assert.AreEqual(2, deleted.First);
        Assert.AreEqual(1, deleted.Second);
        Assert.IsNotNull(deleted.Fresh);
    }
}
