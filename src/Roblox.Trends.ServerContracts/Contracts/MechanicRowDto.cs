namespace Roblox.Trends.Contracts;

public sealed record MechanicRowDto(
	string Mechanic,
	int GameCount,
	decimal? GrowthScore,
	decimal? OpportunityScore,
	string Phase,
	string Confidence);
