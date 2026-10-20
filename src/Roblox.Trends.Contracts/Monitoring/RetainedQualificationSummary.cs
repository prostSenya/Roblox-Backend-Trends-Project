using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

/// <summary>
/// A lower-bound analytical count over CURRENTLY retained Universe IDs. Unknowns include
/// never-evaluated, incomplete history, expired and stale qualifications.
/// </summary>
public sealed record RetainedQualificationSummary(DateTime AsOfUtc, string PolicyVersion,
    long RetainedCandidates, long FreshQualifiedRising, long FreshEvaluatedNotRising,
    long UnknownOrStale, long GenreDiscoveryCandidates, string Coverage,
    string Scope = "live_retained_discovery_origins_only",
    string CountMeaning = "qualified_rising_is_a_fresh_confirmed_lower_bound");
