using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Jobs;

public interface ICollectionJobs
{
	Task<BackendResult<JobAcceptedDto>> CreateRobloxAsync(long universeId, CancellationToken cancellationToken);
	Task<BackendResult<CollectionJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken);
}
