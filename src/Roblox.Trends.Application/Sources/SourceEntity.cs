namespace Roblox.Trends.Application.Sources;

public sealed record SourceEntity(
	string ExternalEntityId,
	string EntityKind,
	string Name,
	string? Url,
	string? DeveloperName = null,
	long? RootPlaceId = null,
	DateTime? CreatedAtUtc = null,
	DateTime? UpdatedAtUtc = null,
	string? ChannelId = null,
	DateTime? MetadataObservedAtUtc = null,
	string? MetadataProvenance = null,
	string? Description = null);
