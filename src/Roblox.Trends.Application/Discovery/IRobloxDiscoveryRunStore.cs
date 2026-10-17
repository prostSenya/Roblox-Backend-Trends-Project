using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public interface IRobloxDiscoveryRunStore
{
	Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, RobloxDiscoveryRunDto run, CancellationToken cancellationToken);
	Task<RobloxDiscoveryRunDto?> ReadAsync(Guid runId, CancellationToken cancellationToken);
	Task<PagedResult<RobloxDiscoveryRunSummaryDto>> ListAsync(PageQuery query, CancellationToken cancellationToken);
}
