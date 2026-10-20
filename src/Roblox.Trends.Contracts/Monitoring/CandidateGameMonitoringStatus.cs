using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

public sealed record CandidateGameMonitoringStatus(long UniverseId, DateTime CheckedAtUtc,
    bool Eligible, IReadOnlyList<string> Sources, string? Mode, string? Reason,
    string? QualificationStatus, string? QualificationPolicyVersion,
    DateTime? ModeSinceUtc, DateTime? NextDueAtUtc, DateTime? LastObservationUtc,
    bool SchedulerEnabled);
