namespace Roblox.Trends.Application.Discovery;

public sealed record DiscoveryCandidatesPage(IReadOnlyList<DiscoveryCandidate> Items,
	long? NextAfterUniverseId, string Ordering, string Consistency, string Retention);
