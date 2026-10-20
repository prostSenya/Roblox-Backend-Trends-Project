namespace Roblox.Trends.Application.Discovery;

public sealed record RetainedCatalogCountsResponse(DateTime AsOfUtc, long RetainedUniqueUniverseIds,
	long NewlyFirstSeenWithinRetainedEvidence, DateTime FromUtc, DateTime UntilUtc,
	long? AnalyticsQualifiedUniverseIds, string AnalyticsQualifiedReason, string NewnessBasis, string Coverage);
