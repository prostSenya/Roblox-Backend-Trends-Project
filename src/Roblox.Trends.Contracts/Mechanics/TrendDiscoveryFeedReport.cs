namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendDiscoveryFeedReport(
	string Status,
	string Metric,
	int Days,
	int HistoryDays,
	DateTime GeneratedAtUtc,
	string PolicyVersion,
	string OpportunityPolicyVersion,
	string CombinationPolicyVersion,
	string LifecyclePolicyVersion,
	string MembershipScope,
	int TotalEligibleFindings,
	int ReturnedItems,
	bool Truncated,
	int ResearchNowLabels,
	int CandidatePairs,
	int WatchItems,
	int RecentObservedTransitions,
	IReadOnlyList<TrendDiscoveryFeedItem> Items,
	IReadOnlyList<string> Cautions);
