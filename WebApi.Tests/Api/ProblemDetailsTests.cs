using System.Net;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Api;

[TestClass]
public class ProblemDetailsTests : ApiTestBase
{
    [TestMethod]
    public async Task Errors_are_problem_json_and_successes_are_json()
    {
        var user = await TestData.CreateUserAsync();
        var cancelledClass = await TestData.CreateClassAsync(isCancelled: true);
        var openClass = await TestData.CreateClassAsync();

        var badRequest = await user.Client.GetAsync("/enrollments/abc");
        var notFound = await user.Client.GetAsync("/enrollments/999999999999");
        var conflict = await user.EnrollAsync(cancelledClass.Id, 1);
        var created = await user.EnrollAsync(openClass.Id, 1);

        await badRequest.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        await notFound.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await conflict.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
        await created.ShouldHaveStatusAsync(HttpStatusCode.Created);
        Assert.AreEqual("application/problem+json", badRequest.Content.Headers.ContentType!.MediaType);
        Assert.AreEqual("application/problem+json", notFound.Content.Headers.ContentType!.MediaType);
        Assert.AreEqual("application/problem+json", conflict.Content.Headers.ContentType!.MediaType);
        Assert.AreEqual("application/json", created.Content.Headers.ContentType!.MediaType);
    }
}
