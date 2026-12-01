using System.Net.Http.Headers;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests.Infrastructure;

public sealed record TestUser(long Id, string Token, HttpClient Client);

public static class TestData
{
    private static int _sequence;
    private static int _farDay;

    public static TestClock Clock => TestHost.Clock;

    public static async Task<T> WithDbAsync<T>(Func<ClubDbContext, Task<T>> action)
    {
        using var scope = TestHost.Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ClubDbContext>();

        return await action(dbContext);
    }

    public static async Task WithDbAsync(Func<ClubDbContext, Task> action)
    {
        await WithDbAsync(async dbContext =>
        {
            await action(dbContext);
            return true;
        });
    }

    public static DateTime FarFutureDay()
    {
        var day = Interlocked.Add(ref _farDay, 3);

        return Clock.UtcNow.Date.AddDays(400 + day);
    }

    public static async Task<TestUser> CreateUserAsync(
        int remainingVisits = 20,
        int validForDays = 30,
        string role = "user")
    {
        var number = Interlocked.Increment(ref _sequence);

        var user = await WithDbAsync(async dbContext =>
        {
            var entity = new User
            {
                Email = $"test-{Guid.NewGuid():N}-{number}@club.test",
                PasswordHash = "not-used",
                Role = role,
                CreatedAt = Clock.UtcNow
            };

            dbContext.Users.Add(entity);
            await dbContext.SaveChangesAsync();

            dbContext.Passes.Add(new Pass
            {
                UserId = entity.Id,
                RemainingVisits = remainingVisits,
                ValidUntil = Clock.Today.AddDays(validForDays)
            });

            await dbContext.SaveChangesAsync();

            return entity;
        });

        var token = TestHost.Factory.Services.GetRequiredService<AccessTokenService>().Create(user).AccessToken;
        var client = TestHost.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return new TestUser(user.Id, token, client);
    }

    public static async Task<Room> CreateRoomAsync()
    {
        return await WithDbAsync(async dbContext =>
        {
            var room = new Room { Name = $"Test room {Interlocked.Increment(ref _sequence)}" };
            dbContext.Rooms.Add(room);
            await dbContext.SaveChangesAsync();
            return room;
        });
    }

    public static async Task<Class> CreateClassAsync(
        long? roomId = null,
        DateTime? startsAt = null,
        int capacity = 10,
        bool isCancelled = false,
        string title = "Test class",
        int durationMinutes = 60)
    {
        var room = roomId ?? (await CreateRoomAsync()).Id;

        return await WithDbAsync(async dbContext =>
        {
            var scheduledClass = new Class
            {
                RoomId = room,
                Title = title,
                StartsAt = startsAt ?? Clock.UtcNow.AddDays(1),
                DurationMinutes = durationMinutes,
                Capacity = capacity,
                IsCancelled = isCancelled
            };

            dbContext.Classes.Add(scheduledClass);
            await dbContext.SaveChangesAsync();
            return scheduledClass;
        });
    }

    public static async Task<Enrollment> CreateEnrollmentAsync(
        long userId,
        long classId,
        int seats,
        string status = EnrollmentStatuses.Active)
    {
        return await WithDbAsync(async dbContext =>
        {
            var enrollment = new Enrollment
            {
                UserId = userId,
                ClassId = classId,
                Seats = seats,
                Status = status,
                CreatedAt = Clock.UtcNow.AddDays(-1),
                CancelledAt = status == EnrollmentStatuses.Cancelled ? Clock.UtcNow.AddHours(-1) : null,
                RefundedVisits = status == EnrollmentStatuses.Cancelled ? seats : null
            };

            dbContext.Enrollments.Add(enrollment);
            await dbContext.SaveChangesAsync();
            return enrollment;
        });
    }

    public static async Task<Pass> GetPassAsync(long userId)
    {
        return await WithDbAsync(dbContext => dbContext.Passes.AsNoTracking().SingleAsync(x => x.UserId == userId));
    }

    public static async Task<Enrollment> GetEnrollmentAsync(long id)
    {
        return await WithDbAsync(dbContext => dbContext.Enrollments.AsNoTracking().SingleAsync(x => x.Id == id));
    }

    public static async Task<int> GetActiveSeatsAsync(long classId)
    {
        return await WithDbAsync(dbContext => dbContext.Enrollments
            .Where(x => x.ClassId == classId && x.Status == EnrollmentStatuses.Active)
            .SumAsync(x => x.Seats));
    }

    public static async Task<List<Enrollment>> GetEnrollmentsAsync(long classId)
    {
        return await WithDbAsync(dbContext => dbContext.Enrollments
            .AsNoTracking()
            .Where(x => x.ClassId == classId)
            .OrderBy(x => x.Id)
            .ToListAsync());
    }

    public static async Task<WaitlistEntry> GetWaitlistEntryAsync(long id)
    {
        return await WithDbAsync(dbContext => dbContext.WaitlistEntries.AsNoTracking().SingleAsync(x => x.Id == id));
    }

    public static async Task SetClassCancelledAsync(long classId)
    {
        await WithDbAsync(dbContext => dbContext.Classes
            .IgnoreQueryFilters()
            .Where(x => x.Id == classId)
            .ExecuteUpdateAsync(x => x.SetProperty(c => c.IsCancelled, true)));
    }

    public static async Task SetPassAsync(long userId, int remainingVisits, DateOnly validUntil)
    {
        await WithDbAsync(dbContext => dbContext.Passes
            .Where(x => x.UserId == userId)
            .ExecuteUpdateAsync(x => x
                .SetProperty(p => p.RemainingVisits, remainingVisits)
                .SetProperty(p => p.ValidUntil, validUntil)));
    }
}
