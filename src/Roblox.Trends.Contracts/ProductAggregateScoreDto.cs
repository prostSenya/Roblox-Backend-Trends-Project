namespace Roblox.Trends.Contracts;

public sealed record ProductAggregateScoreDto(decimal? Value, int EligibleGames, int VerifiedOwnerGroups,
	decimal Coverage, string? MissingReason);
