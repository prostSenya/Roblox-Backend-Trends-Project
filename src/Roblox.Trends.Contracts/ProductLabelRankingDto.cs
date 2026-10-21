namespace Roblox.Trends.Contracts;

public sealed record ProductLabelRankingDto(string Label, int Games, int VerifiedOwnerGroups,
	ProductAggregateScoreDto Popularity, ProductAggregateScoreDto Growth, ProductAggregateScoreDto Opportunity,
	string Phase, int KnownPhaseGames, IReadOnlyDictionary<string, int> PhaseCounts, IReadOnlyList<string> Reasons);
