namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public abstract class ObservationRow : RetainedRow
{
	public Guid Id { get; set; }
	public string SemanticKey { get; set; } = string.Empty;
	public string PayloadHash { get; set; } = string.Empty;
	public string SourceId { get; set; } = string.Empty;
	public string ExternalEntityId { get; set; } = string.Empty;
	public string EntityKind { get; set; } = string.Empty;
	public string MetricKey { get; set; } = string.Empty;
	public decimal Value { get; set; }
	public string UnitScale { get; set; } = string.Empty;
	public DateTime WindowStartUtc { get; set; }
	public DateTime WindowEndUtc { get; set; }
	public DateTime ObservedAtUtc { get; set; }
	public DateTime CollectedAtUtc { get; set; }
	public string? Region { get; set; }
	public string? Language { get; set; }
	public string DataQuality { get; set; } = string.Empty;
	public string Provenance { get; set; } = string.Empty;
	public string AdapterVersion { get; set; } = string.Empty;
}
