namespace Roblox.Trends.Application.Discovery;

public sealed record DiscoveryCatalogCounts(long RetainedCandidates, long NewlySeenWithinRetainedEvidence,
	DateTime FromUtc, DateTime UntilUtc);
