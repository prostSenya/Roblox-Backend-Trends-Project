namespace Roblox.Trends.Application.Persistence;

public sealed record GameMetadata(long UniverseId, long? RootPlaceId, string Name, string DeveloperName, DateTime? CreatedAtUtc = null,
	string? Description = null, DateTime? DescriptionObservedAtUtc = null,
	DateTime? UpdatedAtUtc = null, string? GameUrl = null, long? CreatorId = null, string? CreatorType = null,
	DateTime? MetadataObservedAtUtc = null, string? MetadataProvenance = null, string? MetadataQuality = null,
	string? IconUrl = null, DateTime? IconObservedAtUtc = null, string? IconProvenance = null);
