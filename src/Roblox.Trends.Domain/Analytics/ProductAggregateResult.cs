namespace Roblox.Trends.Domain.Analytics;

public sealed record ProductAggregateResult(int Games, int VerifiedOwnerGroups, ProductAggregateScore Popularity,
	ProductAggregateScore Growth, ProductAggregateScore Opportunity, string Phase, int KnownPhaseGames,
	IReadOnlyDictionary<string, int> PhaseCounts, IReadOnlyList<string> Reasons);
