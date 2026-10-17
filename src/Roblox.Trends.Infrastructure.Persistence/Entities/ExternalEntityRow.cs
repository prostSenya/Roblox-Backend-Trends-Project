namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class ExternalEntityRow : RetainedRow
{
	public Guid Id { get; set; }
	public string SourceId { get; set; } = string.Empty;
	public string ExternalEntityId { get; set; } = string.Empty;
	public string EntityKind { get; set; } = string.Empty;
	public string Title { get; set; } = string.Empty;
	public string? Url { get; set; }
	public DateTime? PublishedAtUtc { get; set; }
	public string? ChannelId { get; set; }
	public DateTime? MetadataObservedAtUtc { get; set; }
	public string? MetadataProvenance { get; set; }
}
