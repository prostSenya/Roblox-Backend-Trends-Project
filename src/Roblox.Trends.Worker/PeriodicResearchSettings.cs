using System.Globalization;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Worker;

public sealed record PeriodicResearchSettings(PeriodicDiscoveryConfiguration Discovery, bool CaptureLifecycle,
	DiscoveryBootstrapConfiguration? BootstrapSearch = null)
{
	public bool AnyDiscovery => Discovery.SearchEnabled || Discovery.RecommendationsEnabled || Discovery.DeveloperEnabled
		|| BootstrapSearch is not null;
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
		bool bootstrapEnabled = configuration.GetValue<bool>(Prefix + "BootstrapSearch:Enabled");
		bool lifecycle = worker.Role == "scheduler" && configuration.GetValue<bool>(Prefix + "Lifecycle:Enabled");
		if ((search || recommendations || developer || bootstrapEnabled) && configuration.GetValue<bool>("Roblox:SharedBudget:Enabled") == false)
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
		DiscoveryBootstrapConfiguration? bootstrap = null;
		if (bootstrapEnabled)
		{
			const string BootstrapPrefix = Prefix + "BootstrapSearch:";
			// Match regular Search configuration: one explicit, semicolon-separated finite query pool.
			string[] queries = (configuration[BootstrapPrefix + "Queries"] ?? string.Empty).Split(';');
			bootstrap = new(ParseUtc(configuration[BootstrapPrefix + "StartedAtUtc"], "StartedAtUtc"),
				ParseUtc(configuration[BootstrapPrefix + "EndsAtUtc"], "EndsAtUtc"), queries,
				configuration.GetValue<int?>(BootstrapPrefix + "MaximumCatalogGames") ?? 2500,
				configuration.GetValue<int?>(BootstrapPrefix + "PagesPerQuery") ?? 2);
			DiscoveryBootstrapPolicy.Validate(bootstrap);
		}
		return new(discovery, lifecycle, bootstrap);
	}

	private static DateTime ParseUtc(string? raw, string name)
	{
		if (raw is null || (raw.EndsWith('Z') == false && raw.EndsWith("+00:00", StringComparison.Ordinal) == false)
			|| DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) == false
			|| value.Offset != TimeSpan.Zero)
		{
			throw new InvalidOperationException($"Worker:ResearchSchedule:BootstrapSearch:{name} must be an explicit UTC timestamp (Z or +00:00).");
		}
		return value.UtcDateTime;
	}
}
