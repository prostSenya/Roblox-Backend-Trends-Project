namespace Roblox.Trends.Application.Growth;

public sealed record GrowthChange(DateTime FromUtc, DateTime UntilUtc, double ActualHours,
    decimal FromValue, decimal UntilValue, decimal Difference, decimal? Percent,
    string? PercentUnavailableReason);
