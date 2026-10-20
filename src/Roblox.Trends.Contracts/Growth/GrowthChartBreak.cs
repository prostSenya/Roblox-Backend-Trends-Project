namespace Roblox.Trends.Application.Growth;

public sealed record GrowthChartBreak(DateTime OlderAtUtc, DateTime NewerAtUtc,
    double ActualGapHours, string Reason);
