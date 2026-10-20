using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendLifecycleDay(DateTime DayUtc, DateTime SampledAtUtc,
    string Stage, string SignalStatus, string? CapturePolicySignature, TrendLifecyclePoint? Evidence);
