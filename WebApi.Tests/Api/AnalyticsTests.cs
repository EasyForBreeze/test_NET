using System.Net;
using WebApi.Contracts.Analytics;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class AnalyticsTests : ApiTestBase
{
    [TestMethod]
    public async Task Aggregates_by_day_and_room_in_order()
    {
        var admin = await TestData.CreateUserAsync(role: "admin");
        var user = await TestData.CreateUserAsync();
        var roomA = await TestData.CreateRoomAsync();
        var roomB = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();

        var a1 = await TestData.CreateClassAsync(roomA.Id, day.AddHours(9), capacity: 10);
        await TestData.CreateClassAsync(roomA.Id, day.AddHours(23).AddMinutes(59), capacity: 5);
        var b1 = await TestData.CreateClassAsync(roomB.Id, day.AddHours(10), capacity: 7);
        await TestData.CreateClassAsync(roomA.Id, day.AddDays(1).AddHours(1), capacity: 4);
        var cancelledClass = await TestData.CreateClassAsync(roomA.Id, day.AddHours(12), capacity: 100);
        await TestData.SetClassCancelledAsync(cancelledClass.Id);
        await TestData.CreateClassAsync(roomB.Id, day.AddDays(2), capacity: 3);

        await TestData.CreateEnrollmentAsync(user.Id, a1.Id, 3);
        await TestData.CreateEnrollmentAsync(user.Id, a1.Id, 2, "cancelled");
        await TestData.CreateEnrollmentAsync(user.Id, b1.Id, 1);
        await TestData.CreateEnrollmentAsync(user.Id, cancelledClass.Id, 5);

        var from = DateOnly.FromDateTime(day);
        var response = await admin.Client.GetAsync($"/analytics/load?from={from:yyyy-MM-dd}&to={from.AddDays(1):yyyy-MM-dd}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var json = await response.ReadJsonAsync();
        json.ShouldHaveExactly("items");
        json.GetProperty("items")[0].ShouldHaveExactly("date", "room", "classesCount", "totalCapacity", "bookedSeats");
        Assert.AreEqual(from.ToString("yyyy-MM-dd"), json.GetProperty("items")[0].GetProperty("date").GetString());

        var items = (await response.ReadAsync<RoomLoadResponse>())!.Items
            .Where(x => x.Room.Id == roomA.Id || x.Room.Id == roomB.Id)
            .ToList();

        Assert.AreEqual(3, items.Count);
        Assert.AreEqual((from, roomA.Id, 2, 15, 3), (items[0].Date, items[0].Room.Id, items[0].ClassesCount, items[0].TotalCapacity, items[0].BookedSeats));
        Assert.AreEqual((from, roomB.Id, 1, 7, 1), (items[1].Date, items[1].Room.Id, items[1].ClassesCount, items[1].TotalCapacity, items[1].BookedSeats));
        Assert.AreEqual((from.AddDays(1), roomA.Id, 1, 4, 0), (items[2].Date, items[2].Room.Id, items[2].ClassesCount, items[2].TotalCapacity, items[2].BookedSeats));
        Assert.AreEqual(roomA.Name, items[0].Room.Name);
    }

    [TestMethod]
    public async Task Filters_by_room_and_allows_single_day()
    {
        var admin = await TestData.CreateUserAsync(role: "admin");
        var roomA = await TestData.CreateRoomAsync();
        var roomB = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        await TestData.CreateClassAsync(roomA.Id, day.AddHours(9));
        await TestData.CreateClassAsync(roomB.Id, day.AddHours(9));
        var date = DateOnly.FromDateTime(day).ToString("yyyy-MM-dd");

        var load = await (await admin.Client.GetAsync($"/analytics/load?from={date}&to={date}&roomId={roomB.Id}"))
            .ReadAsync<RoomLoadResponse>();
        var unknown = await (await admin.Client.GetAsync($"/analytics/load?from={date}&to={date}&roomId=987654321"))
            .ReadAsync<RoomLoadResponse>();

        Assert.AreEqual(roomB.Id, load!.Items.Single().Room.Id);
        Assert.AreEqual(0, unknown!.Items.Count);
    }

    [TestMethod]
    public async Task Accepts_extreme_dates()
    {
        var admin = await TestData.CreateUserAsync(role: "admin");
        var room = await TestData.CreateRoomAsync();
        var day = TestData.FarFutureDay();
        await TestData.CreateClassAsync(room.Id, day.AddHours(9));

        var response = await admin.Client.GetAsync($"/analytics/load?from=0001-01-01&to=9999-12-31&roomId={room.Id}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var load = await response.ReadAsync<RoomLoadResponse>();
        Assert.AreEqual(DateOnly.FromDateTime(day), load!.Items.Single().Date);
    }

    [TestMethod]
    public async Task Forbidden_for_regular_user()
    {
        var user = await TestData.CreateUserAsync();

        var response = await user.Client.GetAsync("/analytics/load?from=2030-01-01&to=2030-01-02");

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    [DataRow("to=2030-01-02")]
    [DataRow("from=2030-01-01")]
    [DataRow("from=2030-01-01T10:00:00&to=2030-01-02")]
    [DataRow("from=2030-01-01&to=2030-01-02T00:00:00Z")]
    [DataRow("from=01.01.2030&to=2030-01-02")]
    [DataRow("from=2030-01-03&to=2030-01-02")]
    [DataRow("from=2030-01-01&to=2030-01-02&roomId=")]
    [DataRow("from=2030-01-01&to=2030-01-02&roomId=x")]
    public async Task Rejects_invalid_query(string query)
    {
        var admin = await TestData.CreateUserAsync(role: "admin");

        var response = await admin.Client.GetAsync($"/analytics/load?{query}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }
}
