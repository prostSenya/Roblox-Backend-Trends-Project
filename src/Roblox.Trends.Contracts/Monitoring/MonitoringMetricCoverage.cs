namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringMetricCoverage(string Metric, long WithObservation, long Missing,
    long Fresh, long Stale, string FreshnessPolicy, long? LatestAtKnownCount);
