namespace Roblox.Trends.Application.Discovery;

/// <summary>All times are relative to still-retained evidence, not first-ever discovery.</summary>
public sealed record DiscoveryCandidate(long UniverseId, DateTime FirstSeenAtUtc, DateTime LastSeenAtUtc,
	DateTime FirstEvidencePersistedAtUtc, DateTime? CandidatePersistedAtUtc, long OriginCount);
