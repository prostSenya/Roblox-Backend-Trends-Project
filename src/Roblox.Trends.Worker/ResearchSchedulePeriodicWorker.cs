using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Mechanics;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Opt-in database-only staging and actual-day capture, independent of provider execution.</summary>
public sealed class ResearchSchedulePeriodicWorker(
	IServiceScopeFactory scopes, PeriodicResearchSettings research, WorkerSettings settings,
	WorkerHeartbeatState heartbeat, TimeProvider clock, ILogger<ResearchSchedulePeriodicWorker> logger) : BackgroundService
{
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		while (stoppingToken.IsCancellationRequested == false)
		{
			heartbeat.RecordCycle();
			try
			{
				await RunTickAsync(stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception exception)
			{
				heartbeat.RecordError("worker_loop_failed");
				logger.LogError(exception, "Periodic research scheduler tick failed");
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

	private async Task RunTickAsync(CancellationToken cancellationToken)
	{
		await using (var scope = scopes.CreateAsyncScope())
		{
			var control = await scope.ServiceProvider.GetRequiredService<ISchedulerControlStore>().ReadAsync(cancellationToken);
			if (control.ChartsDiscoveryEnabled == false && control.ChartsMeasurementsEnabled == false
				&& control.CandidateMonitoringEnabled == false && control.CatalogMaintenanceEnabled == false)
			{
				logger.LogDebug("Periodic research plan creation paused at scheduler revision {Revision}", control.Revision);
				return;
			}
		}
		if (research.BootstrapSearch is { } bootstrap
			&& DiscoveryBootstrapPolicy.IsActive(bootstrap, clock.GetUtcNow().UtcDateTime))
		{
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				long catalogCount = await scope.ServiceProvider.GetRequiredService<IDiscoveryBootstrapCatalogCounter>()
					.CountLiveUniverseIdsAsync(cancellationToken);
				if (catalogCount < bootstrap.MaximumCatalogGames)
				{
					DiscoveryStageResult result = await scope.ServiceProvider.GetRequiredService<PeriodicDiscoveryPlanner>()
						.StageBootstrapSearchAsync(bootstrap, cancellationToken);
					logger.LogInformation("Bootstrap Search: {Status}, roots {Roots}, created {Created}",
						result.Status, result.Candidates, result.Created);
					if (result.Created > 0)
					{
						heartbeat.RecordWork();
					}
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception exception)
			{
				heartbeat.RecordError("worker_loop_failed");
				logger.LogError(exception, "Bootstrap Search staging failed; regular sources continue");
			}
		}
		foreach (string source in new[] { "roblox_search", "roblox_recommendations", "roblox_developer" })
		{
			if (PeriodicDiscoveryPolicy.IsEnabled(source, research.Discovery) == false)
			{
				continue;
			}
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				DiscoveryStageResult result = await scope.ServiceProvider.GetRequiredService<PeriodicDiscoveryPlanner>()
					.StageCurrentAsync(source, research.Discovery, cancellationToken);
				logger.LogInformation("Periodic source {Source}: {Status}, roots {Roots}, created {Created}",
					source, result.Status, result.Candidates, result.Created);
				if (result.Created > 0)
				{
					heartbeat.RecordWork();
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception exception)
			{
				heartbeat.RecordError("worker_loop_failed");
				logger.LogError(exception, "Periodic source {Source} staging failed; other sources continue", source);
			}
		}
		if (research.CaptureLifecycle == false || PeriodicDiscoveryPolicy.IsLifecycleCaptureDue(clock.GetUtcNow().UtcDateTime) == false)
		{
			return;
		}
		foreach (string type in new[] { "mechanic", "theme" })
		{
			foreach (string metric in new[] { "visits", "ccu" })
			{
				try
				{
					await using var scope = scopes.CreateAsyncScope();
					TrendLifecycleCaptureResult result = await scope.ServiceProvider.GetRequiredService<ITrendLifecycleStore>()
						.CaptureAsync(type, metric, PeriodicDiscoveryPolicy.LifecycleDays, cancellationToken);
					logger.LogInformation("Daily lifecycle {Type}/{Metric}: {Status}, day {Day}, labels {Labels}, reason {Reason}",
						type, metric, result.Status, result.DayUtc, result.Labels, result.Reason);
				}
				catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception exception)
				{
					heartbeat.RecordError("worker_loop_failed");
					logger.LogError(exception, "Daily lifecycle {Type}/{Metric} capture failed; other captures continue", type, metric);
				}
			}
		}
	}
}
