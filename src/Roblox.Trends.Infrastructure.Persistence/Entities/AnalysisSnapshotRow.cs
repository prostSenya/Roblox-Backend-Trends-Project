namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class AnalysisSnapshotRow : RetainedRow
{
	public Guid SnapshotId { get; set; }
	public string AlgorithmVersion { get; set; } = string.Empty;
	public DateTime CreatedAtUtc { get; set; }
	public DateTime PeriodStartUtc { get; set; }
	public DateTime PeriodEndUtc { get; set; }
	public string GamesJson { get; set; } = "[]";
	public string InputsJson { get; set; } = "{}";
}
