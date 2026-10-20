using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record LabelTrendReport(
	string LabelType,
	string Metric,
	string Unit,
	int Days,
	DateTime AsOfUtc,
	string GrowthPolicyVersion,
	string AggregatePolicyVersion,
	string MembershipScope,
	string Status,
	int? CatalogGames,
	int? LabeledGames,
	int? OverlappingGames,
	LabelTrendAggregate? AllGames,
	LabelTrendAggregate? UnlabeledGames,
	IReadOnlyList<LabelTrendRow> Labels);
