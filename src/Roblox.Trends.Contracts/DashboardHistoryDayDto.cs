namespace Roblox.Trends.Contracts;

public sealed record DashboardHistoryDayDto(DateTime DayUtc, string Status, DashboardCaptureDto? Capture,
	IReadOnlyList<DashboardKpiChangeDto> Changes);
