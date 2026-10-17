namespace Roblox.Trends.Contracts;

/// <summary>
/// Snapshot v2 VisitsDelta7d uses a nominal seven-day observed pair within the declared tolerance.
/// Actual endpoints and duration are exposed in the snapshot's temporal evidence; missing values remain null.
/// </summary>
public sealed record GameListItemDto(
	long UniverseId,
	string Name,
	string DeveloperName,
	string? MainMechanic,
	string? Theme,
	decimal? VisitsDelta7d,
	int? CcuNow,
	decimal? PopularityScore,
	decimal? GrowthScore,
	decimal? OpportunityScore,
	string Phase,
	string Confidence);
