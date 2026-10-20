using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendLifecycleLabelHistory(
    string Label, string CurrentStage, DateTime? FirstObservedAtUtc,
    int ConsecutiveObservedDaysInStage, int? ObservedDaysFromEmergingToAcceleration,
    IReadOnlyList<TrendLifecycleDay> History,
    IReadOnlyList<TrendLifecycleTransition> Transitions,
    IReadOnlyList<string> Cautions);
