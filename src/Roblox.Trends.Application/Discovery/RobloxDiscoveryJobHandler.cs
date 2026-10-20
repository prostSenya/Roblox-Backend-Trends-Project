using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public sealed class RobloxDiscoveryJobHandler(IRobloxChartsSource source, IRobloxDiscoveryRunStore runs)
{
	public async Task<bool> ExecuteAsync(JobLease job, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		if (job.SourceId != "roblox" ||
			!RobloxDiscoveryPlan.TryParse(job.PayloadJson, out RobloxDiscoveryPlan plan) ||
			job.JobType != (plan.Version == 2 ? RobloxDiscoveryJobs.GenreJobType : RobloxDiscoveryJobs.JobType))
		{
			throw new JobExecutionException("invalid_roblox_discovery_job");
		}
		RobloxDiscoveryRunDto run = await source.DiscoverAsync(job.JobId, plan, cancellationToken);
		return await runs.SaveAndCompleteAsync(job.JobId, job.LeaseToken, run, cancellationToken);
	}

}
