using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Dashboard;

public interface IDashboardHistory
{
	Task<BackendResult<DashboardHistoryDto>> ReadAsync(int historyDays, CancellationToken cancellationToken);
	Task<DashboardCaptureResult> CaptureCurrentDayAsync(CancellationToken cancellationToken);
}

public sealed record DashboardCaptureResult(string Status, DateTime DayUtc, string? Reason = null);
