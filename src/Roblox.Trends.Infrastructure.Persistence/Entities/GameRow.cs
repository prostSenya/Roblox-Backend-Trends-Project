namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class GameRow : RetainedRow
{
	public long UniverseId { get; set; }
	public long? RootPlaceId { get; set; }
	public string Name { get; set; } = string.Empty;
	public string DeveloperName { get; set; } = string.Empty;
	public DateTime? CreatedAtUtc { get; set; }
	public DateTime FirstSeenAtUtc { get; set; }
}
