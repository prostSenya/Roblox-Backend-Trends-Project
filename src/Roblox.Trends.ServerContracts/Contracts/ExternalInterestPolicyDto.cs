namespace Roblox.Trends.Contracts;

public sealed record ExternalInterestPolicyDto(
	decimal YouTubeActivityWeight,
	decimal SearchInterestWeight,
	string Formula,
	string MissingDataPolicy,
	string Scope);
