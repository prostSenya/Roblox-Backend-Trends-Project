namespace Roblox.Trends.Application.Discovery;

/// <summary>Operator opt-ins and offline query input; the approved bounds are held by policy.</summary>
public sealed record PeriodicDiscoveryConfiguration(
	bool SearchEnabled, bool RecommendationsEnabled, bool DeveloperEnabled,
	IReadOnlyList<string> ManualSearchQueries, int GeneratedSearchQueries);
