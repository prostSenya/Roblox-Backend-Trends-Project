namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringCatalogCoverage(DateTime ObservedAtUtc, string Scope,
    string Source, string Consistency, string Coverage, long RetainedUniverseIds,
    long MultiOriginUniverseIds, long WithAnyObservation, long WithoutRetainedObservation,
    MonitoringMetricCoverage Ccu, MonitoringMetricCoverage Visits,
    MonitoringMetricCoverage Favorites, long FreshRising, long FreshEvaluatedNotRising,
    long UnknownOrStaleQualification, string QualificationPolicyVersion,
    string? FirstMeasurementJobStatus, IReadOnlyList<string> PartialReasonCodes);
