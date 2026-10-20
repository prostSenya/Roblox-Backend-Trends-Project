using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendLifecyclePoint(
    string Label,
    string Stage,
    string SignalStatus,
    int TotalGames,
    int EligibleGames,
    int RisingGames,
    int FallingGames,
    int RecentGames,
    decimal? MedianPercent,
    int AcceleratingGames,
    decimal? TopPositiveDeltaSharePercent,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Cautions);
