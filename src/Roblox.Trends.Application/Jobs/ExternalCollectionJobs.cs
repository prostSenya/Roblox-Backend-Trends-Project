using System.Text.Json;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Jobs;

public sealed class ExternalCollectionJobs(IJobQueue queue, IJobReader jobs) : IExternalCollectionJobs
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<BackendResult<JobAcceptedDto>> CreateAsync(string sourceId, ExternalCollectionRequestDto request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		if (sourceId != "youtube")
		{
			return BackendResult<JobAcceptedDto>.Unavailable(sourceId is "tiktok" or "google_trends" or "wordstat"
				? "manual_source_input_required" : "source_not_supported");
		}
		var payload = new ExternalCollectionJobPayload(sourceId, request.ExternalEntityIds, request.Query, request.Limit);
		if (payload.IsValid() == false)
		{
			return BackendResult<JobAcceptedDto>.Unavailable("invalid_external_collection_request");
		}
		Guid id = await queue.EnqueueAsync(new JobRequest("source_collection", JsonSerializer.Serialize(payload, s_jsonOptions), sourceId, Priority: 1), cancellationToken);
		return BackendResult<JobAcceptedDto>.Success(new JobAcceptedDto(id));
	}

	public async Task<BackendResult<CollectionJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken)
	{
		JobInfo? job = await jobs.GetAsync(jobId, cancellationToken);
		return job is null || job.JobType != "source_collection"
			? BackendResult<CollectionJobStatusDto>.NotFound()
			: BackendResult<CollectionJobStatusDto>.Success(new CollectionJobStatusDto(job.JobId, job.Status, job.ErrorCode));
	}
}
