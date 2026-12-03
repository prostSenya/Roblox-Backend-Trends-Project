using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Creates bounded durable scan work; HTTP is performed by collection workers.</summary>
public sealed class UniverseScanPeriodicWorker(IServiceScopeFactory scopes, WorkerSettings settings,
	UniverseScanOptions options, WorkerHeartbeatState heartbeat, TimeProvider clock,
	ILogger<UniverseScanPeriodicWorker> logger) : BackgroundService
{
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		if (settings.Role != "scheduler" || !settings.EnableUniverseScan || !options.Enabled)
		{
			return;
		}
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				var controls = await scope.ServiceProvider.GetRequiredService<ISchedulerControlStore>().ReadAsync(stoppingToken);
				if (controls.CandidateMonitoringEnabled)
				{
					var evaluated = await scope.ServiceProvider.GetRequiredService<IUniverseCandidateRegistry>().RunOnceAsync(stoppingToken);
					if (evaluated.Promoted > 0 || evaluated.Excluded > 0)
					{
						logger.LogInformation("Universe candidates: evaluated {Count}, promoted {Promoted}, excluded {Excluded}",
							evaluated.Evaluated, evaluated.Promoted, evaluated.Excluded);
					}
					if (controls.CatalogMaintenanceEnabled)
					{
						var outcome = await scope.ServiceProvider.GetRequiredService<IUniverseScanScheduler>().RunOnceAsync(options, stoppingToken);
						if (outcome.Scheduled)
						{
							logger.LogInformation("Universe scan staged {JobId}: {Reason}", outcome.JobId, outcome.Reason);
						}
					}
				}
				heartbeat.RecordCycle();
				await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception exception)
			{
				heartbeat.RecordError("worker_loop_failed");
				logger.LogError(exception, "Universe scan scheduling failed");
				await Task.Delay(TimeSpan.FromSeconds(10), clock, stoppingToken);
			}
		}
	}
}
