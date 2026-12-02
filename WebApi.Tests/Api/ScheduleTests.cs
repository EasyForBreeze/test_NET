using System.Net;
using WebApi.Contracts.Schedule;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class ScheduleTests : ApiTestBase
{
    private static string Iso(DateTime value)
    {
        return value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
    }

    [TestMethod]
    public async Task Returns_classes_of_period_with_free_and_own_seats()
    {
        var user = await TestData.CreateUserAsync();
        var other = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        var first = await TestData.CreateClassAsync(room.Id, day.AddHours(9), capacity: 5, title: "Morning");
        var second = await TestData.CreateClassAsync(room.Id, day.AddHours(18), capacity: 3);
        await TestData.CreateClassAsync(room.Id, day.AddHours(12), isCancelled: true);
        await TestData.CreateClassAsync(room.Id, day.AddDays(1));
        await TestData.CreateEnrollmentAsync(user.Id, first.Id, 1);
        await TestData.CreateEnrollmentAsync(user.Id, first.Id, 2);
        await TestData.CreateEnrollmentAsync(user.Id, first.Id, 1, "cancelled");
        await TestData.CreateEnrollmentAsync(other.Id, second.Id, 3);

        var response = await user.Client.GetAsync($"/schedule?from={Iso(day)}&to={Iso(day.AddDays(1))}&roomId={room.Id}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("items", "continuationToken");
        json.GetProperty("items")[0].ShouldHaveExactly(
            "classId", "title", "startsAt", "durationMinutes", "room", "capacity", "freeSeats", "mySeats");

        var schedule = await response.ReadAsync<ScheduleResponse>();
        Assert.IsNull(schedule!.ContinuationToken);
        Assert.AreEqual(2, schedule.Items.Count);
        var morning = schedule.Items[0];
        Assert.AreEqual(first.Id, morning.ClassId);
        Assert.AreEqual("Morning", morning.Title);
        Assert.AreEqual(room.Name, morning.Room.Name);
        Assert.AreEqual(5, morning.Capacity);
        Assert.AreEqual(2, morning.FreeSeats);
        Assert.AreEqual(3, morning.MySeats);
        Assert.AreEqual(second.Id, schedule.Items[1].ClassId);
        Assert.AreEqual(0, schedule.Items[1].FreeSeats);
        Assert.AreEqual(0, schedule.Items[1].MySeats);
    }

    [TestMethod]
    public async Task Free_seats_never_negative()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        var scheduledClass = await TestData.CreateClassAsync(room.Id, day.AddHours(10), capacity: 2);
        await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, 3);

        var schedule = await (await user.Client.GetAsync($"/schedule?from={Iso(day)}&to={Iso(day.AddDays(1))}&roomId={room.Id}"))
            .ReadAsync<ScheduleResponse>();

        Assert.AreEqual(0, schedule!.Items.Single().FreeSeats);
    }

    [TestMethod]
    public async Task Rejects_token_issued_for_other_filters()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        await TestData.CreateClassAsync(room.Id, day.AddHours(9));
        await TestData.CreateClassAsync(room.Id, day.AddHours(10));
        var baseUrl = $"/schedule?from={Iso(day)}&to={Iso(day.AddDays(1))}&limit=1";

        var first = await (await user.Client.GetAsync($"{baseUrl}&roomId={room.Id}")).ReadAsync<ScheduleResponse>();
        var token = Uri.EscapeDataString(first!.ContinuationToken!);

        var sameFilters = await user.Client.GetAsync($"{baseUrl}&roomId={room.Id}&continuationToken={token}");
        var otherRoom = await user.Client.GetAsync($"{baseUrl}&continuationToken={token}");
        var otherPeriod = await user.Client.GetAsync(
            $"/schedule?from={Iso(day)}&to={Iso(day.AddDays(2))}&roomId={room.Id}&continuationToken={token}");

        await sameFilters.ShouldHaveStatusAsync(HttpStatusCode.OK);
        await otherRoom.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        await otherPeriod.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Pages_through_classes_with_equal_start_times()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        var ids = new List<long>();

        for (var i = 0; i < 5; i++)
        {
            ids.Add((await TestData.CreateClassAsync(room.Id, day.AddHours(10))).Id);
        }

        ids.Add((await TestData.CreateClassAsync(room.Id, day.AddHours(8))).Id);
        var expected = ids.Skip(5).Concat(ids.Take(5)).ToList();
        var seen = new List<long>();
        string? token = null;
        var pages = 0;

        do
        {
            var url = $"/schedule?from={Iso(day)}&to={Iso(day.AddDays(1))}&roomId={room.Id}&limit=2";

            if (token is not null)
            {
                url += $"&continuationToken={Uri.EscapeDataString(token)}";
            }

            var page = await (await user.Client.GetAsync(url)).ReadAsync<ScheduleResponse>();
            seen.AddRange(page!.Items.Select(x => x.ClassId));
            token = page.ContinuationToken;
            pages++;
        }
        while (token is not null && pages < 10);

        CollectionAssert.AreEqual(expected, seen);
        Assert.AreEqual(3, pages);
    }

    [TestMethod]
    public async Task Interprets_times_without_offset_as_utc_and_converts_offsets()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        var scheduledClass = await TestData.CreateClassAsync(room.Id, day.AddHours(10));

        var withoutOffset = await (await user.Client.GetAsync(
                $"/schedule?from={day.AddHours(10):yyyy-MM-ddTHH:mm:ss}&to={day.AddHours(11):yyyy-MM-ddTHH:mm:ss}&roomId={room.Id}"))
            .ReadAsync<ScheduleResponse>();
        var withOffset = await (await user.Client.GetAsync(
                $"/schedule?from={Uri.EscapeDataString(day.AddHours(13).ToString("yyyy-MM-ddTHH:mm:ss") + "+03:00")}&to={Uri.EscapeDataString(day.AddHours(14).ToString("yyyy-MM-ddTHH:mm:ss") + "+03:00")}&roomId={room.Id}"))
            .ReadAsync<ScheduleResponse>();
        var excludedEnd = await (await user.Client.GetAsync(
                $"/schedule?from={Iso(day)}&to={Iso(day.AddHours(10))}&roomId={room.Id}"))
            .ReadAsync<ScheduleResponse>();

        Assert.AreEqual(scheduledClass.Id, withoutOffset!.Items.Single().ClassId);
        Assert.AreEqual(scheduledClass.Id, withOffset!.Items.Single().ClassId);
        Assert.AreEqual(0, excludedEnd!.Items.Count);
    }

    [TestMethod]
    public async Task Submicrosecond_bounds_keep_the_interval_half_open()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var start = TestData.FarFutureDay();
        var scheduledClass = await TestData.CreateClassAsync(room.Id, start);
        var boundary = start.AddTicks(1);

        var before = await user.Client.GetAsync($"/schedule?roomId={room.Id}&from={start:O}&to={boundary:O}");
        var after = await user.Client.GetAsync($"/schedule?roomId={room.Id}&from={boundary:O}&to={DateTime.MaxValue:O}");
        Assert.AreEqual(scheduledClass.Id, (await before.ReadAsync<ScheduleResponse>())!.Items.Single().ClassId);
        Assert.AreEqual(0, (await after.ReadAsync<ScheduleResponse>())!.Items.Count);
    }

    [TestMethod]
    public async Task Unknown_room_gives_empty_list()
    {
        var user = await TestData.CreateUserAsync();
        var day = TestData.FarFutureDay();

        var schedule = await (await user.Client.GetAsync($"/schedule?from={Iso(day)}&to={Iso(day.AddDays(1))}&roomId=987654321"))
            .ReadAsync<ScheduleResponse>();

        Assert.AreEqual(0, schedule!.Items.Count);
        Assert.IsNull(schedule.ContinuationToken);
    }

    [TestMethod]
    public async Task Uses_default_limit_of_twenty()
    {
        var user = await TestData.CreateUserAsync();
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();

        for (var i = 0; i < 21; i++)
        {
            await TestData.CreateClassAsync(room.Id, day.AddMinutes(i));
        }

        var schedule = await (await user.Client.GetAsync($"/schedule?from={Iso(day)}&to={Iso(day.AddDays(1))}&roomId={room.Id}"))
            .ReadAsync<ScheduleResponse>();

        Assert.AreEqual(20, schedule!.Items.Count);
        Assert.IsNotNull(schedule.ContinuationToken);
    }

    [TestMethod]
    [DataRow("from=2030-01-01&to=2030-01-02&limit=")]
    [DataRow("from=2030-01-01&to=2030-01-02&limit=%20")]
    [DataRow("from=2030-01-01&to=2030-01-02&roomId=")]
    [DataRow("from=2030-01-01&to=2030-01-02&continuationToken=")]
    [DataRow("to=2030-01-02T00:00:00Z")]
    [DataRow("from=2030-01-01T00:00:00Z")]
    [DataRow("from=yesterday&to=2030-01-02T00:00:00Z")]
    [DataRow("from=2030-01-02T00:00:00Z&to=2030-01-02T00:00:00Z")]
    [DataRow("from=2030-01-03T00:00:00Z&to=2030-01-02T00:00:00Z")]
    [DataRow("from=2030-01-01T00:00:00Z&to=2030-01-02T00:00:00Z&roomId=abc")]
    [DataRow("from=2030-01-01T00:00:00Z&to=2030-01-02T00:00:00Z&limit=0")]
    [DataRow("from=2030-01-01T00:00:00Z&to=2030-01-02T00:00:00Z&limit=101")]
    [DataRow("from=2030-01-01T00:00:00Z&to=2030-01-02T00:00:00Z&limit=ten")]
    [DataRow("from=2030-01-01T00:00:00Z&to=2030-01-02T00:00:00Z&continuationToken=not-a-token")]
    public async Task Rejects_invalid_query(string query)
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.GetAsync($"/schedule?{query}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task Requires_token()
    {
        var response = await TestHost.Factory.CreateClient().GetAsync("/schedule?from=2030-01-01&to=2030-01-02");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
