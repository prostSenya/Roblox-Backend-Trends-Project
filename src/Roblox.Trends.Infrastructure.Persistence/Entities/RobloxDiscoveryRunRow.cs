namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class RobloxDiscoveryRunRow : RetainedRow
{
	public Guid Id { get; set; }
	public string Status { get; set; } = string.Empty;
	public DateTime StartedAtUtc { get; set; }
	public DateTime CompletedAtUtc { get; set; }
	public int UniqueGameCount { get; set; }
	public string ContentJson { get; set; } = string.Empty;
}
