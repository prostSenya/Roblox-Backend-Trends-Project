using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record EarlySignalSnapshot(
    DateTime AtUtc,
    string Status,
    int TotalGames,
    int MetricEligibleGames,
    int UnknownGames,
    int RisingGames,
    int FallingGames,
    int UnchangedGames,
    int PercentEligibleGames,
    decimal? MedianPercent,
    int GamesWithKnownCreationDate,
    int RecentGames,
    int RisingGamesWithDeveloperName,
    int DistinctRisingDeveloperNames,
    int AccelerationEligibleGames,
    int AcceleratingGames,
    decimal? TopPositiveDeltaSharePercent,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Cautions);
