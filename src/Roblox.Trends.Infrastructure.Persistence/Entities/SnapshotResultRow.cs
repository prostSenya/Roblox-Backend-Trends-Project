namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class SnapshotResultRow : RetainedRow
{
	public Guid Id { get; set; }
	public Guid SnapshotId { get; set; }
	public string EntityKind { get; set; } = string.Empty;
	public string EntityId { get; set; } = string.Empty;
	public decimal? PopularityScore { get; set; }
	public decimal? GrowthScore { get; set; }
	public decimal? OpportunityScore { get; set; }
	public string Phase { get; set; } = "insufficient_history";
	public string Confidence { get; set; } = "low";
}
