using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendLifecycleReport(
    string Status, string LabelType, string Metric, int Days, int HistoryDays,
    string PolicyVersion, string CaptureMethod, string MembershipScope,
    int CapturedDays, int MissingCaptureDays,
    IReadOnlyList<TrendLifecycleLabelHistory> Labels);
