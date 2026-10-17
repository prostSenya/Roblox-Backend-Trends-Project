namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class SearchImportRow : RetainedRow
{
	public Guid Id { get; set; }
	public string PayloadHash { get; set; } = string.Empty;
	public string ContextHash { get; set; } = string.Empty;
	public string RawCsvSha256 { get; set; } = string.Empty;
	public string RawCsv { get; set; } = string.Empty;
	public string ContentJson { get; set; } = string.Empty;
	public int SeriesCount { get; set; }
	public int PointCount { get; set; }
}
