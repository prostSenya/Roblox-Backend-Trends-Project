namespace Roblox.Trends.Infrastructure.Persistence.Entities;

/// <summary>One immutable, bounded JSON capture for each UTC date / label type / metric / period.</summary>
public sealed class TrendLifecycleCaptureRow : RetainedRow
{
    public Guid Id { get; set; }
    public DateTime DayUtc { get; set; }
    public DateTime SampledAtUtc { get; set; }
    public string LabelType { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public int Days { get; set; }
    public string PolicyVersion { get; set; } = string.Empty;
    public string ContentJson { get; set; } = string.Empty;
}
