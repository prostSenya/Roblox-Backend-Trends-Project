using System.Text.Json;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Jobs;

public sealed class CollectionJobs(IJobQueue queue, IJobReader jobs) : ICollectionJobs
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<BackendResult<JobAcceptedDto>> CreateRobloxAsync(long universeId, CancellationToken cancellationToken)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(universeId);
		var id = await queue.EnqueueAsync(new JobRequest("collection", JsonSerializer.Serialize(new CollectionJobPayload(universeId), s_jsonOptions), "roblox"), cancellationToken);
		return BackendResult<JobAcceptedDto>.Success(new JobAcceptedDto(id));
	}

	public async Task<BackendResult<CollectionJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken)
	{
		var job = await jobs.GetAsync(jobId, cancellationToken);
		return job is null || job.JobType != "collection"
			? BackendResult<CollectionJobStatusDto>.NotFound()
			: BackendResult<CollectionJobStatusDto>.Success(new CollectionJobStatusDto(job.JobId, job.Status, job.ErrorCode));
	}
}
