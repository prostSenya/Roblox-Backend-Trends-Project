using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Worker;

public sealed record PeriodicResearchSettings(PeriodicDiscoveryConfiguration Discovery, bool CaptureLifecycle)
{
	public bool AnyDiscovery => Discovery.SearchEnabled || Discovery.RecommendationsEnabled || Discovery.DeveloperEnabled;
	public bool AnyEnabled => AnyDiscovery || CaptureLifecycle;

	public static PeriodicResearchSettings Read(IConfiguration configuration, WorkerSettings worker)
	{
		bool eligible = worker.Role == "scheduler" || worker.Role == "collection" && worker.SourceId == "roblox";
		if (eligible == false)
		{
			return new(new(false, false, false, [], 0), false);
		}
		const string Prefix = "Worker:ResearchSchedule:";
		bool search = configuration.GetValue<bool>(Prefix + "Search:Enabled");
		bool recommendations = configuration.GetValue<bool>(Prefix + "Recommendations:Enabled");
		bool developer = configuration.GetValue<bool>(Prefix + "Developer:Enabled");
		bool lifecycle = worker.Role == "scheduler" && configuration.GetValue<bool>(Prefix + "Lifecycle:Enabled");
		if ((search || recommendations || developer) && configuration.GetValue<bool>("Roblox:SharedBudget:Enabled") == false)
		{
			throw new InvalidOperationException("Periodic discovery requires Roblox:SharedBudget:Enabled=true.");
		}
		string[] manual = search && configuration[Prefix + "Search:Queries"] is { } raw
			? PeriodicDiscoveryPolicy.NormalizeManualQueries(raw.Split(';')) : [];
		int generated = search
			? configuration.GetValue<int?>(Prefix + "Search:GeneratedQueries") ?? (manual.Length == 0 ? 3 : 0)
			: 0;
		var discovery = new PeriodicDiscoveryConfiguration(search, recommendations, developer, manual, generated);
		PeriodicDiscoveryPolicy.Validate(discovery);
		return new(discovery, lifecycle);
	}
}
