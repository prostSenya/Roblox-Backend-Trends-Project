namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class DashboardCaptureRow : RetainedRow
{
	public DateTime DayUtc { get; set; }
	public string PolicyVersion { get; set; } = string.Empty;
	public DateTime StartedAtUtc { get; set; }
	public DateTime CompletedAtUtc { get; set; }
	public string ContentJson { get; set; } = "{}";
}
