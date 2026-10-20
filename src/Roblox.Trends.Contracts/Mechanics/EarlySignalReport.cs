using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

public sealed record EarlySignalReport(
    string Status,
    string LabelType,
    string Metric,
    string Unit,
    int Days,
    DateTime AsOfUtc,
    string PolicyVersion,
    string GrowthPolicyVersion,
    string MembershipScope,
    string HistoryMethod,
    int? CatalogGames,
    int? AcceptedLabeledGames,
    IReadOnlyList<EarlySignalLabel> Signals);
