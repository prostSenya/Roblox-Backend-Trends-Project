using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoredGameMetric(string Key, string Unit, decimal? Value,
    DateTime? ObservedAtUtc, string Availability, string Freshness, GrowthWindow? Window1Day,
    GrowthWindow? Window3Days, GrowthWindow? Window7Days);
