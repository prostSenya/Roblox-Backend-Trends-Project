namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class ClassificationRow : RetainedRow
{
	public Guid Id { get; set; }
	public string TargetKind { get; set; } = string.Empty;
	public string TargetId { get; set; } = string.Empty;
	public string LabelType { get; set; } = string.Empty;
	public string LabelValue { get; set; } = string.Empty;
	public string Confidence { get; set; } = string.Empty;
	public string Source { get; set; } = string.Empty;
	public string Status { get; set; } = "accepted";
	public bool EvidenceCurrent { get; set; } = true;
	public string? EvidenceJson { get; set; }
	public string? ReviewedBy { get; set; }
	public DateTime? ReviewedAtUtc { get; set; }
	public string? ReviewNote { get; set; }
}
