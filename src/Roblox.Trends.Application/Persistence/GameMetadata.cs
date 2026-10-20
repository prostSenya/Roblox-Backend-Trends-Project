namespace Roblox.Trends.Application.Persistence;

public sealed record GameMetadata(long UniverseId, long? RootPlaceId, string Name, string DeveloperName, DateTime? CreatedAtUtc = null,
	string? Description = null, DateTime? DescriptionObservedAtUtc = null);
