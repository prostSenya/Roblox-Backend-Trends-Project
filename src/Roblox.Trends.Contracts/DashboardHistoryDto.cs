namespace Roblox.Trends.Contracts;

public sealed record DashboardHistoryDto(string PolicyVersion, DateTime AsOfUtc, int HistoryDays,
	IReadOnlyList<DashboardHistoryDayDto> Days, IReadOnlyList<string> Limitations);
