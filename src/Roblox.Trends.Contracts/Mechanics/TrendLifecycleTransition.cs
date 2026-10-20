using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendLifecycleTransition(
    DateTime FromDayUtc, DateTime ToDayUtc, string FromStage, string ToStage,
    string Kind, int UnobservedDays);
