using Microsoft.Extensions.Configuration;

namespace Roblox.Trends.Worker;

public sealed record WorkerSettings(string Role, string SourceId, TimeSpan PollInterval, TimeSpan LeaseDuration, TimeSpan ScheduleInterval, bool EnableCatalogMonitoring = false)
{
	public static WorkerSettings Read(IConfiguration configuration)
	{
		var role = configuration["Worker:Role"] ?? "collection";
		if (role is not ("collection" or "analysis" or "export" or "scheduler" or "cleanup"))
		{
			throw new InvalidOperationException("Worker:Role must be collection, analysis, export, scheduler or cleanup.");
		}

		var source = configuration["Worker:SourceId"] ?? "roblox";
		if (source is not ("roblox" or "youtube" or "tiktok" or "google_trends" or "wordstat"))
		{
			throw new InvalidOperationException("Worker:SourceId is not supported.");
		}

        if (configuration.GetValue<bool>("Worker:EnableCatalogMonitoring") &&
            !configuration.GetValue<bool>("Roblox:SharedBudget:Enabled"))
            throw new InvalidOperationException(
                "Candidate monitoring requires Roblox:SharedBudget:Enabled=true for coordinated HTTP quotas.");

		return new WorkerSettings(role, source, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5),
            configuration.GetValue<bool>("Worker:EnableCatalogMonitoring"));
	}
}
