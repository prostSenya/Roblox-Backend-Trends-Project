using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

/// <summary>
/// Read-only, retained-evidence catalog. FirstSeen is the first retained discovery occurrence,
/// not a lifetime discovery date; Unmeasured means no retained compatible observation.
/// </summary>
public interface IMonitoredGamesReader
{
    Task<MonitoredGamesPage> BrowseAsync(MonitoredGamesQuery query, CancellationToken cancellationToken);
}

public sealed class MonitoredGamesCursorExpiredException : Exception
{
    public MonitoredGamesCursorExpiredException() : base("The retained-evidence pagination cursor has expired; restart from page one.") { }
}
