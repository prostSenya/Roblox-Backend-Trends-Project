using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Jobs;

public interface IExternalCollectionJobs
{
	Task<BackendResult<JobAcceptedDto>> CreateAsync(string sourceId, ExternalCollectionRequestDto request, CancellationToken cancellationToken);
	Task<BackendResult<CollectionJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken);
}
