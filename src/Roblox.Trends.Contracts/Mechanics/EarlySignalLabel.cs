using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record EarlySignalLabel(
    string Label,
    string CurrentStatus,
    bool NewlyEmergingComparedWithPreviousDay,
    IReadOnlyList<EarlySignalSnapshot> History);
