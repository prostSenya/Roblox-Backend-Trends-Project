namespace Roblox.Trends.Contracts;

public sealed record DashboardKpiChangeDto(string Key, decimal? AbsoluteChange, decimal? PercentChange,
	DateTime? PreviousDayUtc, IReadOnlyList<string> Reasons);
