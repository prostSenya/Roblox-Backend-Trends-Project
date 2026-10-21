namespace Roblox.Trends.Domain.Analytics;

public sealed record ProductAggregateSample(long UniverseId, string? OwnerGroup, decimal? PopularityScore,
	decimal? GrowthScore, decimal? OpportunityScore, string Phase, bool IndependentExternalConfirmation);
