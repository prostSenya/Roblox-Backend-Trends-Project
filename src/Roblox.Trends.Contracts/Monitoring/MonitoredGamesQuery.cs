using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoredGamesQuery(
    string Source = "all", string? Search = null, string Mode = "all", string Qualification = "all",
    string Measurement = "all", string SortBy = "last_discovered", int Limit = 50, string? Cursor = null);
