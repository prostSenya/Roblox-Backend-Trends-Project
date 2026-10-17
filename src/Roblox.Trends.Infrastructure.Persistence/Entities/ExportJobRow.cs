namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class ExportJobRow : RetainedRow
{
	public Guid JobId { get; set; }
	public Guid ReportId { get; set; }
	public string Provider { get; set; } = "google_drive";
	public string? FileUrl { get; set; }
	public string Status { get; set; } = "queued";
	public string? ErrorCode { get; set; }
}
