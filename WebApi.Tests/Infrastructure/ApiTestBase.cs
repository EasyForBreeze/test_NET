namespace WebApi.Tests.Infrastructure;

public abstract class ApiTestBase
{
    protected static TestClock Clock => TestHost.Clock;

    [TestInitialize]
    public void ResetClock()
    {
        TestHost.Clock.Reset();
    }
}
