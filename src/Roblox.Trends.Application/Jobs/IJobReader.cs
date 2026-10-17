namespace Roblox.Trends.Application.Jobs;

public interface IJobReader
{
	Task<JobInfo?> GetAsync(Guid jobId, CancellationToken cancellationToken);
}
