namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class GameRow : RetainedRow
{
	public long UniverseId { get; set; }
	public long? RootPlaceId { get; set; }
	public string Name { get; set; } = string.Empty;
	public string? Description { get; set; }
	public DateTime? DescriptionObservedAtUtc { get; set; }
	public string? DescriptionProvenance { get; set; }
	public string DeveloperName { get; set; } = string.Empty;
	public DateTime? CreatedAtUtc { get; set; }
	public DateTime? UpdatedAtUtc { get; set; }
	public string? GameUrl { get; set; }
	public long? CreatorId { get; set; }
	public string? CreatorType { get; set; }
	public DateTime? MetadataObservedAtUtc { get; set; }
	public string? MetadataProvenance { get; set; }
	public string? MetadataQuality { get; set; }
	public string? IconUrl { get; set; }
	public DateTime? IconObservedAtUtc { get; set; }
	public string? IconProvenance { get; set; }
	public DateTime FirstSeenAtUtc { get; set; }
}
