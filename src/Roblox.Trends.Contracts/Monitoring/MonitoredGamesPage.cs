using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoredGamesPage(DateTime AsOfUtc, DateTime CursorExpiresAtUtc,
    string Scope, string Consistency, string PolicyVersion, MonitoredGamesQuery Query,
    IReadOnlyList<MonitoredGameItem> Items, bool HasMore, string? NextCursor,
    IReadOnlyList<string> PartialReasonCodes);
