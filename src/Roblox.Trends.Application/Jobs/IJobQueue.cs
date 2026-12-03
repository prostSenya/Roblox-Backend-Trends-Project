namespace Roblox.Trends.Application.Jobs;

public interface IJobQueue
{
	Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken);
	Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken);
	/// <summary>Claim exactly one known work item, never another plan's queued work.</summary>
	Task<JobLease?> ClaimSpecificAsync(Guid jobId, string jobType, string sourceId, string owner,
		TimeSpan leaseDuration, CancellationToken cancellationToken) =>
		Task.FromException<JobLease?>(new NotSupportedException("Specific-job claims are not supported."));
	Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson, CancellationToken cancellationToken);
	Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken);
	Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable, TimeSpan retryDelay, CancellationToken cancellationToken);
	/// <summary>
	/// Release a live lease for shared_rate_limited, refunding only this claim's attempt.
	/// The UTC retry deadline is capped by existing job retention and must be at most one day ahead.
	/// </summary>
	Task<bool> DeferAsync(Guid jobId, Guid leaseToken, string reason, DateTime retryAtUtc, CancellationToken cancellationToken) =>
		Task.FromException<bool>(new NotSupportedException("Permit deferrals are not supported."));
}
