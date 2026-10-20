namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringFreshnessQuery(string? Mode = null, int Limit = 50,
    long? AfterUniverseId = null);
