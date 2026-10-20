namespace Roblox.Trends.Application.Growth;

public sealed record GameGrowthReport(long UniverseId, string PolicyVersion, DateTime AsOfUtc,
    MetricGrowth Ccu, MetricGrowth Visits,
    string QualificationStatus, string QualificationReason, GrowthQualification? Qualification = null);
