namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendDiscoveryFeedItem(
	string Id,
	string Kind,
	string Priority,
	string SourceStatus,
	string? LabelType,
	string? Label,
	string? Mechanic,
	string? Theme,
	string SuggestedAction,
	int Games,
	int EligibleGames,
	int RisingGames,
	int RecentGames,
	decimal? MedianGrowthPercent,
	string? LastCapturedStage,
	TrendFeedTransition? RecentObservedTransition,
	IReadOnlyList<long> ExampleUniverseIds,
	IReadOnlyList<string> Evidence,
	IReadOnlyList<string> BlockingReasons,
	IReadOnlyList<string> Cautions);
