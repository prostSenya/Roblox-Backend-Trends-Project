namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public abstract class RetainedRow
{
	public DateTime PersistedAtUtc { get; set; }
	public DateTime ExpiresAtUtc { get; set; }
}
