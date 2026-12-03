using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RobloxChartsPermitDeferralTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalPermitWaitReachesWorkerWithoutBecomingCompletedUnavailableRun(bool genre)
    {
        DateTime retryAt = DateTime.UtcNow.AddMinutes(2);
        using var client = new HttpClient(new Denied(retryAt));
        var source = new RobloxChartsSourceAdapter(client, TimeProvider.System);
        var error = await Assert.ThrowsAsync<RobloxSharedBudgetDeferredException>(() =>
            source.DiscoverAsync(Guid.NewGuid(), genre ? RobloxDiscoveryPlan.Genre : RobloxDiscoveryPlan.Legacy, default));
        Assert.Equal("shared_rate_limited", error.ReasonCode);
        Assert.Equal(retryAt, error.RetryAtUtc);
    }

    private sealed class Denied(DateTime retryAt) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new RobloxSharedBudgetDeferredException("shared_rate_limited", retryAt);
    }
}
