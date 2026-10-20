using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record MechanicThemeCombinationReport(
	string Status,
	string Metric,
	string Unit,
	int Days,
	DateTime AsOfUtc,
	string PolicyVersion,
	string GrowthPolicyVersion,
	string MembershipScope,
	int? CatalogGames,
	int? GamesWithBothLabelTypes,
	int TotalPairs,
	int ReturnedPairs,
	bool Truncated,
	IReadOnlyList<MechanicThemeCombination> Combinations,
	IReadOnlyList<string> Cautions);
