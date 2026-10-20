using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

public sealed record CandidateMonitoringStatus(string PolicyVersion, DateTime CheckedAtUtc,
    int EligibleGames, int ActiveGames, int ReserveGames, int ProbeGames, int ChartsOwnedGames,
    int DueGames, int DeferredGames, DateTime? NextDueAtUtc, bool SchedulerEnabled);
