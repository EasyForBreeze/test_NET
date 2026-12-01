using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using WebApi.Contracts.Enrollments;
using WebApi.Contracts.Waitlist;

namespace WebApi.Tests.Infrastructure;

public static class HttpExtensions
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<HttpResponseMessage> PostJsonAsync(
        this HttpClient client,
        string url,
        object? body,
        string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);

        if (body is not null)
        {
            var json = body as string ?? JsonSerializer.Serialize(body, JsonOptions);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> EnrollAsync(this TestUser user, long classId, int seats, string? key = null)
    {
        return user.Client.PostJsonAsync("/enrollments", new { classId, seats }, key ?? Guid.NewGuid().ToString());
    }

    public static async Task<EnrollmentResponse> EnrollOkAsync(this TestUser user, long classId, int seats)
    {
        var response = await user.EnrollAsync(classId, seats);
        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        return (await response.ReadAsync<EnrollmentResponse>())!;
    }

    public static Task<HttpResponseMessage> JoinWaitlistAsync(this TestUser user, long classId, int seats, string? key = null)
    {
        return user.Client.PostJsonAsync("/enrollments/waitlist", new { classId, seats }, key ?? Guid.NewGuid().ToString());
    }

    public static async Task<WaitlistEntryResponse> JoinWaitlistOkAsync(this TestUser user, long classId, int seats)
    {
        var response = await user.JoinWaitlistAsync(classId, seats);
        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        return (await response.ReadAsync<WaitlistEntryResponse>())!;
    }

    public static Task<HttpResponseMessage> CancelAsync(this TestUser user, long enrollmentId)
    {
        return user.Client.PostJsonAsync($"/enrollments/{enrollmentId}/cancel", null);
    }

    public static Task<HttpResponseMessage> ChangeSeatsAsync(this TestUser user, long enrollmentId, int seats)
    {
        return user.Client.PostJsonAsync($"/enrollments/{enrollmentId}/seats", new { seats });
    }

    public static async Task<T?> ReadAsync<T>(this HttpResponseMessage response)
    {
        return await response.Content.ReadFromJsonAsync<T>(JsonOptions);
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task ShouldHaveStatusAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"Expected {(int)expected}, got {(int)response.StatusCode}: {body}");
        }
    }

    public static async Task ShouldBeConflictAsync(this HttpResponseMessage response, string reason)
    {
        await response.ShouldHaveStatusAsync(HttpStatusCode.Conflict);

        var json = await response.ReadJsonAsync();

        Assert.AreEqual(409, json.GetProperty("status").GetInt32());
        Assert.AreEqual(reason, json.GetProperty("reason").GetString());
    }

    public static void ShouldHaveExactly(this JsonElement element, params string[] properties)
    {
        var actual = element.EnumerateObject().Select(x => x.Name).OrderBy(x => x).ToArray();
        var expected = properties.OrderBy(x => x).ToArray();

        CollectionAssert.AreEqual(expected, actual, $"Properties: {string.Join(", ", actual)}");
    }
}
