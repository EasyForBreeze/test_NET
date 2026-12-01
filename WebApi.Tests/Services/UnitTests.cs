using DataAccessLayer.Entities;
using DataAccessLayer.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using StackExchange.Redis;
using WebApi.Http;
using WebApi.RateLimiting;
using WebApi.Services;
using WebApi.Services.Caching;
using WebApi.Services.Enrollments;
using WebApi.Services.Idempotency;
using WebApi.Services.Schedule;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Services;

[TestClass]
public class ContinuationTokenTests
{
    private static readonly DateTime From = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = new(2030, 1, 8, 0, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void Round_trips_cursor()
    {
        var cursor = new ScheduleCursor(new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1230), 77);
        var fingerprint = ContinuationToken.Fingerprint(From, To, 5);

        var token = ContinuationToken.Encode(cursor, fingerprint);

        Assert.IsTrue(ContinuationToken.TryDecode(token, fingerprint, out var decoded));
        Assert.AreEqual(cursor, decoded);
        Assert.AreEqual(DateTimeKind.Utc, decoded!.StartsAt.Kind);
    }

    [TestMethod]
    public void Rejects_token_issued_for_other_filters()
    {
        var cursor = new ScheduleCursor(From.AddHours(1), 1);
        var token = ContinuationToken.Encode(cursor, ContinuationToken.Fingerprint(From, To, null));

        Assert.IsFalse(ContinuationToken.TryDecode(token, ContinuationToken.Fingerprint(From, To, 5), out _));
        Assert.IsFalse(ContinuationToken.TryDecode(token, ContinuationToken.Fingerprint(From, To.AddDays(1), null), out _));
        Assert.IsFalse(ContinuationToken.TryDecode(token, ContinuationToken.Fingerprint(From.AddTicks(10), To, null), out _));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("@@@")]
    [DataRow("djI6MToy")]
    [DataRow("djE6eDoy")]
    [DataRow("djE6MTI=")]
    [DataRow("djE6MToyOkFCQw")]
    public void Rejects_malformed_tokens(string token)
    {
        Assert.IsFalse(ContinuationToken.TryDecode(token, ContinuationToken.Fingerprint(From, To, null), out _));
    }
}

[TestClass]
public class IsoParsingTests
{
    [TestMethod]
    [DataRow("2030-01-02T03:04:05Z", "2030-01-02T03:04:05")]
    [DataRow("2030-01-02T03:04:05", "2030-01-02T03:04:05")]
    [DataRow("2030-01-02T06:04:05+03:00", "2030-01-02T03:04:05")]
    [DataRow("2030-01-02T03:04", "2030-01-02T03:04:00")]
    [DataRow("2030-01-02T03:04:05.123456Z", "2030-01-02T03:04:05.123456")]
    [DataRow("2030-01-02", "2030-01-02T00:00:00")]
    public void Parses_iso_date_time_as_utc(string input, string expected)
    {
        Assert.IsTrue(IsoParsing.TryParseUtcDateTime(input, out var value));
        Assert.AreEqual(DateTimeKind.Utc, value.Kind);
        Assert.AreEqual(DateTime.Parse(expected), DateTime.SpecifyKind(value, DateTimeKind.Unspecified));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("tomorrow")]
    [DataRow("01/02/2030")]
    [DataRow("2030-13-01T00:00:00Z")]
    public void Rejects_non_iso_date_time(string? input)
    {
        Assert.IsFalse(IsoParsing.TryParseUtcDateTime(input, out _));
    }

    [TestMethod]
    public void Parses_only_plain_dates()
    {
        Assert.IsTrue(IsoParsing.TryParseDate("2026-09-22", out var date));
        Assert.AreEqual(new DateOnly(2026, 9, 22), date);
        Assert.IsFalse(IsoParsing.TryParseDate("2026-09-22T00:00:00", out _));
        Assert.IsFalse(IsoParsing.TryParseDate("22.09.2026", out _));
        Assert.IsFalse(IsoParsing.TryParseDate(null, out _));
    }

    [TestMethod]
    public void Parses_ids()
    {
        Assert.IsTrue(IsoParsing.TryParseId("42", out var id));
        Assert.AreEqual(42, id);
        Assert.IsTrue(IsoParsing.TryParseId("-1", out _));
        Assert.IsFalse(IsoParsing.TryParseId("4x", out _));
        Assert.IsFalse(IsoParsing.TryParseId("99999999999999999999", out _));
    }
}

[TestClass]
public class BookingRulesTests
{
    private static readonly DateTime Now = new(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static Class ClassAt(DateTime startsAt, bool cancelled = false, int capacity = 10)
    {
        return new Class { StartsAt = startsAt, IsCancelled = cancelled, Capacity = capacity };
    }

    [TestMethod]
    public void Class_is_started_from_its_start_moment()
    {
        Assert.IsTrue(BookingRules.HasStarted(ClassAt(Now), Now));
        Assert.IsFalse(BookingRules.HasStarted(ClassAt(Now.AddTicks(1)), Now));
    }

    [TestMethod]
    public void Cancelled_class_reason_wins_over_started()
    {
        Assert.AreEqual(ConflictReasons.ClassCancelled, BookingRules.CheckClassOpen(ClassAt(Now.AddHours(-1), cancelled: true), Now)!.Reason);
        Assert.AreEqual(ConflictReasons.ClassStarted, BookingRules.CheckClassOpen(ClassAt(Now.AddHours(-1)), Now)!.Reason);
        Assert.IsNull(BookingRules.CheckClassOpen(ClassAt(Now.AddHours(1)), Now));
    }

    [TestMethod]
    public void Pass_is_valid_through_valid_until_inclusive()
    {
        var today = DateOnly.FromDateTime(Now);

        Assert.IsNull(BookingRules.CheckPassCanPay(new Pass { ValidUntil = today, RemainingVisits = 1 }, 1, today));
        Assert.AreEqual(ConflictReasons.PassExpired, BookingRules.CheckPassCanPay(new Pass { ValidUntil = today.AddDays(-1), RemainingVisits = 0 }, 1, today)!.Reason);
        Assert.AreEqual(ConflictReasons.PassExhausted, BookingRules.CheckPassCanPay(new Pass { ValidUntil = today, RemainingVisits = 1 }, 2, today)!.Reason);
    }

    [TestMethod]
    public void Capacity_check_does_not_overflow()
    {
        Assert.IsTrue(BookingRules.FitsCapacity(ClassAt(Now, capacity: 5), 3, 2));
        Assert.IsFalse(BookingRules.FitsCapacity(ClassAt(Now, capacity: 5), 3, 3));
        Assert.IsFalse(BookingRules.FitsCapacity(ClassAt(Now, capacity: 5), 3, int.MaxValue));
    }

    [TestMethod]
    public void Refund_depends_on_time_left_and_club_cancellation()
    {
        var enrollment = new Enrollment { Seats = 3 };

        Assert.AreEqual(3, BookingRules.RefundOnCancel(ClassAt(Now.AddHours(2)), enrollment, Now));
        Assert.AreEqual(0, BookingRules.RefundOnCancel(ClassAt(Now.AddHours(2).AddTicks(-10)), enrollment, Now));
        Assert.AreEqual(3, BookingRules.RefundOnCancel(ClassAt(Now.AddHours(-5), cancelled: true), enrollment, Now));
    }
}

[TestClass]
public class ClubClockTests
{
    [TestMethod]
    public void Truncates_to_microseconds_in_utc()
    {
        var clock = new TestClock();
        clock.Set(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(1234567));

        var now = new ClubClock(clock).UtcNow;

        Assert.AreEqual(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(1234560), now);
        Assert.AreEqual(DateTimeKind.Utc, now.Kind);
        Assert.AreEqual(new DateOnly(2030, 1, 1), new ClubClock(clock).Today);
    }
}

[TestClass]
public class IdempotencyRequestTests
{
    [TestMethod]
    public void Hashes_key_and_request_and_separates_users()
    {
        var a = new IdempotencyRequest(1, "enrollment", "key", "1:2");
        var b = new IdempotencyRequest(2, "enrollment", "key", "1:2");
        var c = new IdempotencyRequest(1, "enrollment", "key", "1:3");

        Assert.AreEqual(64, a.KeyHash.Length);
        Assert.AreEqual(a.KeyHash, b.KeyHash);
        Assert.AreNotEqual(a.LockKey, b.LockKey);
        Assert.AreNotEqual(a.RequestHash, c.RequestHash);
        Assert.AreEqual(a.LockKey, new IdempotencyRequest(1, "enrollment", "key", "9:9").LockKey);
    }
}

[TestClass]
public class ServiceResultTests
{
    [TestMethod]
    public void Keeps_value_or_error()
    {
        var success = ServiceResult<int>.Success(2);
        ServiceResult<int> failure = ServiceError.Conflict("reason");

        Assert.IsTrue(success.IsSuccess);
        Assert.AreEqual(2, success.Value);
        Assert.IsFalse(failure.IsSuccess);
        Assert.AreEqual(ServiceErrorKind.Conflict, failure.Error!.Kind);
        Assert.AreEqual("reason", failure.Error.Reason);
    }
}

[TestClass]
public class RedisConnectionOptionsTests
{
    [TestMethod]
    public void Fails_fast_and_does_not_block_startup()
    {
        var options = RedisConnectionOptions.Create("localhost:6380,defaultDatabase=1");

        Assert.IsFalse(options.AbortOnConnectFail);
        Assert.AreSame(BacklogPolicy.FailFast, options.BacklogPolicy);
        Assert.IsTrue(options.AsyncTimeout <= 1000);
        Assert.IsTrue(options.SyncTimeout <= 1000);
        Assert.AreEqual(1, options.DefaultDatabase);
    }
}

[TestClass]
public class TransactionRunnerTests
{
    [TestMethod]
    public void Detects_deadlock_and_serialization_failures_in_inner_exceptions()
    {
        var deadlock = new PostgresException("deadlock", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
        var serialization = new PostgresException("serialization", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure);
        var other = new PostgresException("unique", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation);

        Assert.IsTrue(TransactionRunner.IsTransient(new InvalidOperationException("wrap", deadlock)));
        Assert.IsTrue(TransactionRunner.IsTransient(serialization));
        Assert.IsFalse(TransactionRunner.IsTransient(other));
        Assert.IsFalse(TransactionRunner.IsTransient(new TimeoutException()));
    }
}

[TestClass]
public class RedisUserRateLimiterTests
{
    private static RedisUserRateLimiter LimiterFailingWith(Exception exception, UserRateLimitOptions? options = null)
    {
        return LimiterFailingWith(exception, new TestClock(), out _, options);
    }

    private static RedisUserRateLimiter LimiterFailingWith(
        Exception exception,
        TimeProvider time,
        out Mock<IDatabase> database,
        UserRateLimitOptions? options = null)
    {
        database = new Mock<IDatabase>();
        database
            .Setup(x => x.ScriptEvaluateAsync(It.IsAny<string>(), It.IsAny<RedisKey[]>(), It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(exception);
        var connection = new Mock<IConnectionMultiplexer>();
        connection.Setup(x => x.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database.Object);

        return new RedisUserRateLimiter(
            connection.Object,
            options ?? new UserRateLimitOptions(),
            NullLogger<RedisUserRateLimiter>.Instance,
            time);
    }

    private static void VerifyRedisCalls(Mock<IDatabase> database, int times)
    {
        database.Verify(
            x => x.ScriptEvaluateAsync(It.IsAny<string>(), It.IsAny<RedisKey[]>(), It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()),
            Times.Exactly(times));
    }

    [TestMethod]
    public async Task Skips_redis_for_break_duration_after_failure_and_probes_once_then()
    {
        var clock = new TestClock();
        using var limiter = LimiterFailingWith(new RedisTimeoutException("hung", CommandStatus.Sent), clock, out var database);

        for (var i = 0; i < 5; i++)
        {
            Assert.IsTrue((await limiter.AcquireAsync(1, CancellationToken.None)).IsAllowed);
        }

        VerifyRedisCalls(database, 1);

        clock.Advance(RedisUserRateLimiter.BreakDuration);
        await limiter.AcquireAsync(1, CancellationToken.None);
        await limiter.AcquireAsync(1, CancellationToken.None);

        VerifyRedisCalls(database, 2);
    }

    [TestMethod]
    public async Task Returns_to_redis_after_successful_probe()
    {
        var clock = new TestClock();
        using var limiter = LimiterFailingWith(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"), clock, out var database);

        await limiter.AcquireAsync(1, CancellationToken.None);
        database
            .Setup(x => x.ScriptEvaluateAsync(It.IsAny<string>(), It.IsAny<RedisKey[]>(), It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisResult.Create(0));
        clock.Advance(RedisUserRateLimiter.BreakDuration);

        for (var i = 0; i < 3; i++)
        {
            Assert.IsTrue((await limiter.AcquireAsync(1, CancellationToken.None)).IsAllowed);
        }

        VerifyRedisCalls(database, 4);
    }

    [TestMethod]
    public async Task Falls_back_to_per_instance_limit_when_redis_is_unavailable()
    {
        using var limiter = LimiterFailingWith(
            new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"),
            new UserRateLimitOptions { PermitLimit = 3, Window = TimeSpan.FromMinutes(1) });

        for (var i = 0; i < 3; i++)
        {
            Assert.IsTrue((await limiter.AcquireAsync(1, CancellationToken.None)).IsAllowed);
        }

        var rejected = await limiter.AcquireAsync(1, CancellationToken.None);
        Assert.IsFalse(rejected.IsAllowed);
        Assert.IsTrue(rejected.RetryAfter > TimeSpan.Zero);
        Assert.IsTrue((await limiter.AcquireAsync(2, CancellationToken.None)).IsAllowed);
    }

    [TestMethod]
    public async Task Allows_request_when_redis_is_unavailable()
    {
        using var limiter = LimiterFailingWith(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"));

        Assert.IsTrue((await limiter.AcquireAsync(1, CancellationToken.None)).IsAllowed);
    }

    [TestMethod]
    public async Task Allows_request_when_redis_times_out()
    {
        using var limiter = LimiterFailingWith(new RedisTimeoutException("hung", CommandStatus.Sent));

        Assert.IsTrue((await limiter.AcquireAsync(1, CancellationToken.None)).IsAllowed);
    }

    [TestMethod]
    public async Task Sliding_window_uses_redis_time_and_frees_oldest_slot()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        using var limiter = new RedisUserRateLimiter(
            connection,
            new UserRateLimitOptions { PermitLimit = 3, Window = TimeSpan.FromMilliseconds(800) },
            NullLogger<RedisUserRateLimiter>.Instance,
            TimeProvider.System);
        var userId = Random.Shared.NextInt64(1_000_000_000, long.MaxValue);

        for (var i = 0; i < 3; i++)
        {
            Assert.IsTrue((await limiter.AcquireAsync(userId, CancellationToken.None)).IsAllowed);
        }

        var rejected = await limiter.AcquireAsync(userId, CancellationToken.None);
        Assert.IsFalse(rejected.IsAllowed);
        Assert.IsTrue(rejected.RetryAfter > TimeSpan.Zero && rejected.RetryAfter <= TimeSpan.FromMilliseconds(800));
        Assert.IsTrue((await limiter.AcquireAsync(userId + 1, CancellationToken.None)).IsAllowed);

        await Task.Delay(rejected.RetryAfter + TimeSpan.FromMilliseconds(50));

        Assert.IsTrue((await limiter.AcquireAsync(userId, CancellationToken.None)).IsAllowed);
    }
}
