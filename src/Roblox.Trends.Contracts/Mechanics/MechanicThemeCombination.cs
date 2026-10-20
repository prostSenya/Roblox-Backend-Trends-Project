using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record MechanicThemeCombination(
	string Mechanic,
	string Theme,
	string Status,
	LabelTrendAggregate Joint,
	LabelTrendAggregate MechanicOnlyBaseline,
	LabelTrendAggregate ThemeOnlyBaseline,
	int RecentGames,
	int RisingDeveloperDisplayNames,
	decimal? LargestPositiveGrowthSharePercent,
	decimal? MedianPercentAboveMechanicOnly,
	decimal? MedianPercentAboveThemeOnly,
	string RelativeComparisonStatus,
	IReadOnlyList<long> ExampleUniverseIds,
	IReadOnlyList<string> Evidence,
	IReadOnlyList<string> BlockingReasons,
	IReadOnlyList<string> Cautions);
