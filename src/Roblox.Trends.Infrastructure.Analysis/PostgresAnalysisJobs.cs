using System.Text.Json;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Analysis;

public sealed class PostgresAnalysisJobs(IJobQueue queue, IJobReader jobs, ISnapshotStore snapshots) : IAnalysisJobs
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<BackendResult<JobAcceptedDto>> CreateAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		if (AnalysisOptions.IsSupported(request) == false)
		{
			return BackendResult<JobAcceptedDto>.Unavailable("analysis_options_not_supported");
		}

		int priority = request.Priority switch { "high" => 2, "normal" => 1, _ => 0 };
		Guid jobId = await queue.EnqueueAsync(new JobRequest("analysis", JsonSerializer.Serialize(request, s_jsonOptions), Priority: priority), cancellationToken);
		return BackendResult<JobAcceptedDto>.Success(new JobAcceptedDto(jobId));
	}

	public async Task<BackendResult<AnalysisJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken)
	{
		JobInfo? job = await jobs.GetAsync(jobId, cancellationToken);
		return job is null || job.JobType != "analysis"
			? BackendResult<AnalysisJobStatusDto>.NotFound()
			: BackendResult<AnalysisJobStatusDto>.Success(new AnalysisJobStatusDto(job.JobId, job.Status, job.ResultId, job.ErrorCode,
				job.ErrorCode is null ? null : "Analysis did not complete; see errorCode."));
	}

	public async Task<BackendResult<AnalysisSnapshotDto>> GetSnapshotAsync(Guid snapshotId, CancellationToken cancellationToken)
	{
		AnalysisSnapshotDto? snapshot = await snapshots.ReadAsync(snapshotId, cancellationToken);
		return snapshot is null
			? BackendResult<AnalysisSnapshotDto>.NotFound()
			: BackendResult<AnalysisSnapshotDto>.Success(snapshot);
	}
}
