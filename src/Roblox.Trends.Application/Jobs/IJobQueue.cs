namespace Roblox.Trends.Application.Jobs;

public interface IJobQueue
{
	Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken);
	Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken);
	Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson, CancellationToken cancellationToken);
	Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken);
	Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable, TimeSpan retryDelay, CancellationToken cancellationToken);
}
