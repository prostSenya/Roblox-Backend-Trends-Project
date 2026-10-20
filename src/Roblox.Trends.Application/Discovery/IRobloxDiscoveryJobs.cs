using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public interface IRobloxDiscoveryJobs
{
	Task<BackendResult<JobAcceptedDto>> CreateAsync(CancellationToken cancellationToken);
	Task<BackendResult<JobAcceptedDto>> CreateGenreAsync(CancellationToken cancellationToken);
	Task<BackendResult<RobloxDiscoveryJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken);
	Task<BackendResult<RobloxDiscoveryRunDto>> GetRunAsync(Guid runId, CancellationToken cancellationToken);
	Task<BackendResult<PagedResult<RobloxDiscoveryRunSummaryDto>>> ListRunsAsync(PageQuery query, CancellationToken cancellationToken);
}
