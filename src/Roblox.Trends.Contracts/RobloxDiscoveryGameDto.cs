namespace Roblox.Trends.Contracts;

public sealed record RobloxDiscoveryGameDto(long UniverseId, long? RootPlaceId, int Position, string Name,
	long? PlayerCount, long? UpVotes, long? DownVotes, string? Genre, bool? IsSponsored, string? GenreL2 = null);
