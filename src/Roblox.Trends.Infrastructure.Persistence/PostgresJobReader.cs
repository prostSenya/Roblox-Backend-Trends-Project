using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresJobReader(TrendsDbContext db) : IJobReader
{
	public Task<JobInfo?> GetAsync(Guid jobId, CancellationToken cancellationToken) => db.Jobs
		.Where(job => job.JobId == jobId)
		.Select(job => new JobInfo(job.JobId, job.JobType, job.Status, job.ResultId, job.ErrorCode))
		.SingleOrDefaultAsync(cancellationToken);
}
