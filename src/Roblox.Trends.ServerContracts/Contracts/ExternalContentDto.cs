namespace Roblox.Trends.Contracts;

public sealed record ExternalContentDto(Guid Id, string SourceId, string ExternalEntityId, string EntityKind, string Title, string? Url,
	DateTime PersistedAtUtc, DateTime ExpiresAtUtc,
	DateTime? PublishedAtUtc = null, string? ChannelId = null, DateTime? MetadataObservedAtUtc = null, string? MetadataProvenance = null);
