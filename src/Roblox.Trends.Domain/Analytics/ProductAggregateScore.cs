namespace Roblox.Trends.Domain.Analytics;

public sealed record ProductAggregateScore(decimal? Value, int EligibleGames, int VerifiedOwnerGroups,
	decimal Coverage, string? MissingReason);
