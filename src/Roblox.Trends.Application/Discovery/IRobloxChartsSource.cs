using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public interface IRobloxChartsSource
{
	Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, CancellationToken cancellationToken);
	Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, RobloxDiscoveryPlan plan, CancellationToken cancellationToken) =>
		DiscoverAsync(runId, cancellationToken);
}
