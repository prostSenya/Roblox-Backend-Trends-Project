namespace Roblox.Trends.Contracts;

public sealed record DashboardCaptureDto(DateTime DayUtc, DateTime StartedAtUtc, DateTime CompletedAtUtc,
	string PolicyVersion, IReadOnlyList<DashboardKpiValueDto> Values);
