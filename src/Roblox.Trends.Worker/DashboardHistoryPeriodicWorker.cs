using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Opt-in daily DB-only capture; database identity and leases own idempotency.</summary>
public sealed class DashboardHistoryPeriodicWorker(IServiceScopeFactory scopes, WorkerSettings settings,
	TimeProvider clock, ILogger<DashboardHistoryPeriodicWorker> logger) : BackgroundService
{
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		while (stoppingToken.IsCancellationRequested == false)
		{
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				var control = await scope.ServiceProvider.GetRequiredService<ISchedulerControlStore>().ReadAsync(stoppingToken);
				if (control.ChartsDiscoveryEnabled || control.ChartsMeasurementsEnabled
					|| control.CandidateMonitoringEnabled || control.CatalogMaintenanceEnabled)
				{
					var result = await scope.ServiceProvider.GetRequiredService<IDashboardHistory>().CaptureCurrentDayAsync(stoppingToken);
					logger.LogDebug("Dashboard daily capture status {Status}, day {DayUtc}, reason {Reason}",
						result.Status, result.DayUtc, result.Reason);
				}
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception exception)
			{
				logger.LogError(exception, "Dashboard daily capture failed; history remains unrecorded");
			}
			try
			{
				await Task.Delay(settings.ScheduleInterval, clock, stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
		}
	}
}
