using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Analysis;

public interface IAnalysisJobs
{
	Task<BackendResult<JobAcceptedDto>> CreateAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken);
	Task<BackendResult<AnalysisJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken);
	Task<BackendResult<AnalysisSnapshotDto>> GetSnapshotAsync(Guid snapshotId, CancellationToken cancellationToken);
}
