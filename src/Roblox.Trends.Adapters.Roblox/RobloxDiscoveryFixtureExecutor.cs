using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// Offline intake for contract tests and reviewed, previously captured response fixtures.
/// Never sends HTTP. Parsing occurs before the queue's atomic page/continuation commit.
/// </summary>
public sealed class RobloxDiscoveryFixtureExecutor(IDiscoveryWorkQueue queue,
    RobloxDiscoveryPageAdapter adapter)
{
    public Task<DiscoveryCommitResult> CompleteFixtureAsync(DiscoveryWorkLease lease,
        string providerJson, DateTime fetchedAtUtc, CancellationToken cancellationToken)
    {
        DiscoveryPageResult page = adapter.Parse(lease.Work, providerJson, fetchedAtUtc);
        return queue.CompletePageAsync(lease, page, cancellationToken);
    }
}
