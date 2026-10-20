using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

/// <summary>Counts are scoped to retained games and current accepted/current-evidence labels.</summary>
public sealed record LabelTrendAggregate(
	int TotalGames,
	int MetricEligibleGames,
	int RisingGames,
	int FallingGames,
	int UnchangedGames,
	int UnknownGames,
	int PercentEligibleGames,
	decimal? PercentMedian,
	int VisitsDeltaEligibleGames,
	decimal? VisitsDeltaSum,
	string? VisitsDeltaUnavailableReason,
	IReadOnlyDictionary<string, int> IncompleteReasons);
