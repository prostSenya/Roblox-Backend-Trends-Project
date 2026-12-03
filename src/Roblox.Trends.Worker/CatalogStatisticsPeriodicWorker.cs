using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Stages current five-minute statistics rounds promptly without accelerating legacy metadata work.</summary>
public sealed class CatalogStatisticsPeriodicWorker(IServiceScopeFactory scopes, WorkerSettings settings,
	WorkerHeartbeatState heartbeatState, TimeProvider clock, ILogger<CatalogStatisticsPeriodicWorker> logger) : BackgroundService
{
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		if (settings.Role != "scheduler" || !settings.EnableCatalogStatistics) return;
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				var controls = await scope.ServiceProvider.GetRequiredService<ISchedulerControlStore>().ReadAsync(stoppingToken);
				bool candidates = settings.EnableCatalogMonitoring && controls.CandidateMonitoringEnabled;
				if (controls.ChartsMeasurementsEnabled || candidates)
				{
					var outcome = await scope.ServiceProvider.GetRequiredService<ICatalogStatisticsScheduler>()
						.RunOnceAsync(controls.ChartsMeasurementsEnabled, candidates, stoppingToken);
					if (outcome.ScheduledBatches > 0)
						logger.LogInformation("Catalog statistics: considered {Games}, scheduled batches {Batches}",
							outcome.ConsideredGames, outcome.ScheduledBatches);
				}
				heartbeatState.RecordCycle();
				await Task.Delay(TimeSpan.FromSeconds(30), clock, stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
			catch (Exception exception)
			{
				heartbeatState.RecordError("worker_loop_failed");
				logger.LogError(exception, "Catalog statistics scheduling failed");
				await Task.Delay(TimeSpan.FromSeconds(10), clock, stoppingToken);
			}
		}
	}
}
