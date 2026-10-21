using System.Text.Json.Serialization;

namespace Roblox.Trends.Contracts;

public sealed record ExternalContentDto(Guid Id, string SourceId, string ExternalEntityId, string EntityKind, string Title, string? Url,
	DateTime PersistedAtUtc, DateTime ExpiresAtUtc,
	DateTime? PublishedAtUtc = null, string? ChannelId = null, DateTime? MetadataObservedAtUtc = null, string? MetadataProvenance = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Tags = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? DurationSeconds = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MetadataQuality = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? ContentMetadataObservedAtUtc = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContentMetadataProvenance = null);
