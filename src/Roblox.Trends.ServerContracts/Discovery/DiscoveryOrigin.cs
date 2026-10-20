namespace Roblox.Trends.Application.Discovery;

/// <summary>
/// One confirmed discovery, not a gameplay observation. OriginKey must be stable for a replay of
/// the same source result; distinct runs, sorts, queries and graph paths have distinct keys.
/// Null fields are unknown, not zero, and source genre context is not the game's genre.
/// </summary>
public sealed record DiscoveryOrigin(
	long UniverseId, string SourceId, string OriginKey, DateTime FetchedAtUtc,
	string EvidenceJson, Guid? RunId = null, Guid? WorkId = null, string? QueryText = null,
	string? GeneratorVersion = null, long? SeedUniverseId = null, string? PathJson = null,
	int? Depth = null, int? Position = null, string? RequestedContextJson = null,
	string? AppliedContextJson = null);
