namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendOpportunityReport(
    string Status,
    string LabelType,
    string Metric,
    int Days,
    int HistoryDays,
    DateTime GeneratedAtUtc,
    string PolicyVersion,
    string EarlySignalPolicyVersion,
    string LifecyclePolicyVersion,
    string ScoreStatus,
    string MembershipScope,
    int TotalCurrentLabels,
    int PastLabelsNotCurrentlyAccepted,
    int ReturnedItems,
    bool Truncated,
    int ResearchNowCount,
    int WatchCount,
    int DeferredCount,
    int InsufficientEvidenceCount,
    IReadOnlyList<TrendOpportunityItem> Opportunities,
    IReadOnlyList<string> Cautions);
