namespace Roblox.Trends.Contracts;

public sealed record ThemeRowDto(
	string Theme,
	int GameCount,
	decimal? GrowthScore,
	decimal? OpportunityScore,
	string Phase,
	string Confidence);
