using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace WebApi.Tests.Infrastructure;

public sealed class ClubApiFactory : ApiApplicationFactory
{
    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
    }
}

public static class TestHost
{
    private static readonly Lazy<ClubApiFactory> LazyFactory = new(() =>
    {
        var factory = new ClubApiFactory();
        _ = factory.Services;
        return factory;
    });

    public static ClubApiFactory Factory => LazyFactory.Value;

    public static TestClock Clock => Factory.Clock;
}
