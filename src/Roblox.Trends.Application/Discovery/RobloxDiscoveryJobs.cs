using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public sealed class RobloxDiscoveryJobs(IJobQueue queue, IJobReader jobs, IRobloxDiscoveryRunStore runs) : IRobloxDiscoveryJobs
{
	public const string JobType = "roblox_discovery";
	public const string Payload = "{\"country\":\"all\",\"device\":\"all\",\"sortIds\":[\"top-trending\",\"up-and-coming\"]}";

	public async Task<BackendResult<JobAcceptedDto>> CreateAsync(CancellationToken cancellationToken)
	{
		Guid id = await queue.EnqueueAsync(new JobRequest(JobType, Payload, "roblox"), cancellationToken);
		return BackendResult<JobAcceptedDto>.Success(new(id));
	}

	public async Task<BackendResult<RobloxDiscoveryJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken)
	{
		JobInfo? job = await jobs.GetAsync(jobId, cancellationToken);
		return job is null || job.JobType != JobType
			? BackendResult<RobloxDiscoveryJobStatusDto>.NotFound()
			: BackendResult<RobloxDiscoveryJobStatusDto>.Success(new(job.JobId, job.Status, job.ErrorCode, job.ResultId));
	}

	public async Task<BackendResult<RobloxDiscoveryRunDto>> GetRunAsync(Guid runId, CancellationToken cancellationToken)
	{
		RobloxDiscoveryRunDto? run = await runs.ReadAsync(runId, cancellationToken);
		return run is null ? BackendResult<RobloxDiscoveryRunDto>.NotFound() : BackendResult<RobloxDiscoveryRunDto>.Success(run);
	}

	public async Task<BackendResult<PagedResult<RobloxDiscoveryRunSummaryDto>>> ListRunsAsync(PageQuery query, CancellationToken cancellationToken)
	{
		return query.IsValid
			? BackendResult<PagedResult<RobloxDiscoveryRunSummaryDto>>.Success(await runs.ListAsync(query, cancellationToken))
			: BackendResult<PagedResult<RobloxDiscoveryRunSummaryDto>>.Invalid("invalid_pagination");
	}
}
