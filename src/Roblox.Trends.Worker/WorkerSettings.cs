using Microsoft.Extensions.Configuration;

namespace Roblox.Trends.Worker;

public sealed record WorkerSettings(string Role, string SourceId, TimeSpan PollInterval, TimeSpan LeaseDuration, TimeSpan ScheduleInterval, bool EnableCatalogMonitoring = false,
	bool EnableAutomaticAlertEvaluation = false, TimeSpan AutomaticAlertInterval = default,
	bool EnableCatalogStatistics = false, bool EnableUniverseScan = false)
{
	public static WorkerSettings Read(IConfiguration configuration)
	{
		var role = configuration["Worker:Role"] ?? "collection";
		if (role is not ("collection" or "analysis" or "export" or "scheduler" or "cleanup" or "discovery_once" or "lifecycle_once" or "alerts_once" or "supervisor"))
		{
			throw new InvalidOperationException("Worker:Role must be collection, analysis, export, scheduler, cleanup, discovery_once, lifecycle_once, alerts_once or supervisor.");
		}

		if (role == "discovery_once" &&
			(!configuration.GetValue<bool>("Roblox:Discovery:EnableOneShot") ||
			 !configuration.GetValue<bool>("Roblox:SharedBudget:Enabled")))
		{
			throw new InvalidOperationException(
				"One-shot Discovery requires explicit EnableOneShot and shared budget opt-in.");
		}

        if (role == "alerts_once" &&
            !configuration.GetValue<bool>("Worker:AlertsOnce:Enabled"))
            throw new InvalidOperationException("Monitoring alert evaluation requires Worker:AlertsOnce:Enabled=true.");

        if (role == "lifecycle_once" &&
            !configuration.GetValue<bool>("Worker:LifecycleOnce:Enabled"))
            throw new InvalidOperationException("Trend lifecycle capture requires Worker:LifecycleOnce:Enabled=true.");

		var source = configuration["Worker:SourceId"] ?? "roblox";
		if (source is not ("roblox" or "youtube" or "tiktok" or "google_trends" or "wordstat"))
		{
			throw new InvalidOperationException("Worker:SourceId is not supported.");
		}

		bool catalogStatistics = configuration.GetValue<bool>("Worker:CatalogStatistics:Enabled")
			&& (role == "scheduler" || role == "collection" && source == "roblox");
		bool universeScan = configuration.GetValue<bool>("Roblox:UniverseScan:Enabled")
			&& (role == "scheduler" || role == "collection" && source == "roblox");
		if (universeScan && (!catalogStatistics || !configuration.GetValue<bool>("Worker:EnableCatalogMonitoring")
			|| !configuration.GetValue<bool>("Roblox:SharedBudget:Enabled")))
		{
			throw new InvalidOperationException("Universe scanning requires catalog statistics, candidate monitoring and shared Roblox budget.");
		}
		if (catalogStatistics && !configuration.GetValue<bool>("Roblox:SharedBudget:Enabled"))
		{
			throw new InvalidOperationException("Catalog statistics requires Roblox:SharedBudget:Enabled=true for coordinated HTTP quotas.");
		}

        if (configuration.GetValue<bool>("Worker:EnableCatalogMonitoring") &&
            !configuration.GetValue<bool>("Roblox:SharedBudget:Enabled"))
            throw new InvalidOperationException(
                "Candidate monitoring requires Roblox:SharedBudget:Enabled=true for coordinated HTTP quotas.");

		bool enableAutomaticAlerts = role == "scheduler" && configuration.GetValue<bool>("Worker:Alerts:Enabled");
		int alertIntervalSeconds = enableAutomaticAlerts
			? configuration.GetValue<int?>("Worker:Alerts:IntervalSeconds") ?? 300
			: 300;
		if (enableAutomaticAlerts && (alertIntervalSeconds < 60 || alertIntervalSeconds > 3600))
		{
			throw new InvalidOperationException(
				"Worker:Alerts:IntervalSeconds must be between 60 and 3600 when automatic evaluation is enabled.");
		}

		return new WorkerSettings(role, source, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5),
			configuration.GetValue<bool>("Worker:EnableCatalogMonitoring"), enableAutomaticAlerts,
			TimeSpan.FromSeconds(alertIntervalSeconds), catalogStatistics, universeScan);
	}
}
