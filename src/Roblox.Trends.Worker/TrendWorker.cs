using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Roblox.Trends.Infrastructure.Persistence;

namespace Roblox.Trends.Worker;

public sealed class TrendWorker(IServiceScopeFactory scopes, WorkerSettings settings, WorkerHeartbeatState heartbeatState, TimeProvider clock, ILogger<TrendWorker> logger) : BackgroundService
{
	private const int CleanupBatchSize = 500;
	private const int MaximumCleanupPasses = 100;
	private readonly string _owner = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		logger.LogInformation("Worker role {Role}, source {SourceId}, owner {Owner} started", settings.Role, settings.SourceId, _owner);
		while (stoppingToken.IsCancellationRequested == false)
		{
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				if (settings.Role == "cleanup")
				{
					var cleanup = scope.ServiceProvider.GetRequiredService<IRetentionCleanup>();
					var totalDeleted = 0;
					var moreExpiredRows = false;
					for (var pass = 0; pass < MaximumCleanupPasses; pass++)
					{
						var deleted = await cleanup.DeleteExpiredAsync(CleanupBatchSize, stoppingToken);
						totalDeleted += deleted.Values.Sum();
						moreExpiredRows = deleted.Values.Any(count => count >= CleanupBatchSize);
						if (moreExpiredRows == false)
						{
							break;
						}
					}
					logger.LogInformation("Retention cleanup removed {RowCount} rows; backlog may remain {Backlog}", totalDeleted, moreExpiredRows);
                    if (totalDeleted > 0) heartbeatState.RecordWork();
                    else heartbeatState.RecordCycle();
					await Task.Delay(moreExpiredRows ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(1), clock, stoppingToken);
				}
				else if (settings.Role == "scheduler")
				{
					var controls = await scope.ServiceProvider.GetRequiredService<ISchedulerControlStore>()
                        .ReadAsync(stoppingToken);
                    if (!controls.CatalogMaintenanceEnabled && !controls.ChartsDiscoveryEnabled
                        && !controls.ChartsMeasurementsEnabled && !controls.CandidateMonitoringEnabled)
                    {
                        logger.LogInformation("Scheduler plan creation paused (revision {Revision})", controls.Revision);
                        heartbeatState.RecordCycle();
                        await Task.Delay(settings.ScheduleInterval, clock, stoppingToken);
                        continue;
                    }
					// Bounded replay of retained pre-catalog Charts runs. This indexes candidates,
					// it does not enroll discovered games in periodic collection jobs.
					int imported = controls.CatalogMaintenanceEnabled
                        ? await scope.ServiceProvider.GetRequiredService<IDiscoveryCatalog>()
                            .ImportRetainedChartsAsync(20, stoppingToken) : 0;
					if (imported > 0) logger.LogInformation("Backfilled {RunCount} retained Charts runs into the catalog", imported);
					// Path catch-up is database-only; no Roblox Search/Recommendations HTTP is enabled.
					// Bound each scheduler tick so a large graph cannot monopolize the worker.
					int replayed = 0;
					for (int batch = 0; controls.CatalogMaintenanceEnabled && batch < 4; batch++)
					{
						var frontier = scope.ServiceProvider.GetRequiredService<IDiscoveryWorkQueue>();
						int completed = await frontier.ProcessPendingPathReplaysAsync(32, stoppingToken);
						replayed += completed;
						if (completed < 32) break;
					}
					if (replayed > 0) logger.LogInformation("Replayed {PathCount} late discovery ancestry paths", replayed);
					var schedule = (controls.ChartsDiscoveryEnabled || controls.ChartsMeasurementsEnabled)
                        ? await scope.ServiceProvider.GetRequiredService<IChartsMonitoringScheduler>()
                            .RunOnceAsync(controls.ChartsDiscoveryEnabled, controls.ChartsMeasurementsEnabled, stoppingToken)
                        : new ChartsScheduleOutcome(0, 0, false, 0, false);
                    logger.LogInformation("Charts scheduler: tracked {TrackedCount}, new measurements {EnqueuedCount}, unverified absence {UnknownCount}, capacity exceeded {CapacityReached}",
                        schedule.TrackedGames, schedule.EnqueuedMeasurements, schedule.UnverifiableAbsences, schedule.CapacityReached);
                    // Disabled by default until cross-source Roblox API budgets and live contracts are accepted.
                    if (settings.EnableCatalogMonitoring && controls.CandidateMonitoringEnabled)
                    {
                        var catalog = await scope.ServiceProvider.GetRequiredService<ICandidateMonitoringScheduler>()
                            .RunOnceAsync(stoppingToken);
                        logger.LogInformation("Candidate monitoring: due {Due}, scheduled {Scheduled}, deferred {Deferred}, Charts-owned {ChartsOwned}, lock {LockAcquired}",
                            catalog.DueCandidates, catalog.Scheduled, catalog.Deferred, catalog.ChartsOwned, catalog.LockAcquired);
                    }
					heartbeatState.RecordCycle();
                    await Task.Delay(settings.ScheduleInterval, clock, stoppingToken);
				}
				else
				{
					var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
					var jobTypes = settings.Role == "collection"
						? settings.EnableCatalogStatistics
							? new[] { "collection", "source_collection", RobloxDiscoveryJobs.JobType, RobloxDiscoveryJobs.GenreJobType, CatalogStatisticsJobPayload.JobType }
							: new[] { "collection", "source_collection", RobloxDiscoveryJobs.JobType, RobloxDiscoveryJobs.GenreJobType }
						: new[] { settings.Role };
					if (settings.Role == "collection" && settings.SourceId == "roblox" && settings.EnableUniverseScan)
					{
						jobTypes = [.. jobTypes, UniverseScanJobPayload.JobType];
					}
					var lease = await queue.ClaimAsync(jobTypes, settings.Role == "collection" ? settings.SourceId : null, _owner, settings.LeaseDuration, stoppingToken);
                    heartbeatState.RecordCycle();
					if (lease is null)
					{
						await Task.Delay(settings.PollInterval, clock, stoppingToken);
						continue;
					}

					await ExecuteJobAsync(scope.ServiceProvider, queue, lease, stoppingToken);
				}
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception exception)
			{
				heartbeatState.RecordError("worker_loop_failed");
                logger.LogError(exception, "Worker role {Role} encountered an execution error", settings.Role);
				await Task.Delay(TimeSpan.FromSeconds(10), clock, stoppingToken);
			}
		}
	}

	private async Task ExecuteJobAsync(IServiceProvider scope, IJobQueue queue, JobLease lease, CancellationToken stoppingToken)
	{
		using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
		var heartbeat = RenewLeaseAsync(lease, operation, heartbeatStop.Token);
		try
		{
			var completed = settings.Role switch
			{
				"collection" when lease.JobType == UniverseScanJobPayload.JobType && settings.EnableUniverseScan => await scope.GetRequiredService<UniverseScanJobHandler>().ExecuteAsync(lease, operation.Token),
				"collection" when lease.JobType == CatalogStatisticsJobPayload.JobType && settings.EnableCatalogStatistics => await scope.GetRequiredService<CatalogStatisticsJobHandler>().ExecuteAsync(lease, operation.Token),
				"collection" when lease.JobType is RobloxDiscoveryJobs.JobType or RobloxDiscoveryJobs.GenreJobType => await scope.GetRequiredService<RobloxDiscoveryJobHandler>().ExecuteAsync(lease, operation.Token),
				"collection" when lease.JobType == "source_collection" => await scope.GetRequiredService<ExternalCollectionJobHandler>().ExecuteAsync(lease, operation.Token),
				"collection" when lease.JobType == "collection" && settings.EnableCatalogStatistics => await scope.GetRequiredService<CatalogMetadataJobHandler>().ExecuteAsync(lease, operation.Token),
				"collection" => await scope.GetRequiredService<CollectionJobHandler>().ExecuteAsync(lease, operation.Token),
				"analysis" => await scope.GetRequiredService<AnalysisJobHandler>().ExecuteAsync(lease, operation.Token),
				"export" => await scope.GetRequiredService<GoogleDriveExportHandler>().ExecuteAsync(lease, operation.Token),
				_ => throw new InvalidOperationException("Unsupported job worker role.")
			};
			logger.LogInformation("Job {JobId} attempt {Attempt} completed with ownership {Owned}", lease.JobId, lease.AttemptCount, completed);
            if (completed) heartbeatState.RecordWork();
		}
		catch (OperationCanceledException) when (operation.IsCancellationRequested)
		{
			logger.LogInformation("Job {JobId} interrupted; its lease allows recovery", lease.JobId);
		}
		catch (Exception exception)
		{
			bool localWait = exception is JobExecutionException { Code: "shared_rate_limited", Retryable: true }
				or RobloxSharedBudgetDeferredException { ReasonCode: "shared_rate_limited" };
			DateTime? retryNotBeforeUtc = exception switch
			{
				JobExecutionException expectedWait => expectedWait.RetryNotBeforeUtc,
				RobloxSharedBudgetDeferredException permitWait => permitWait.RetryAtUtc,
				_ => null
			};
			if (localWait && LocalQuotaDeferral.TryGetRetryAt("shared_rate_limited", retryNotBeforeUtc,
					clock.GetUtcNow().UtcDateTime, out DateTime deferredUntil))
			{
				bool owned = await queue.DeferAsync(lease.JobId, lease.LeaseToken, "shared_rate_limited",
					deferredUntil, stoppingToken);
				logger.LogInformation("Job {JobId} awaits a local permit until {RetryAtUtc}; ownership {Owned}",
					lease.JobId, deferredUntil, owned);
				return;
			}
			heartbeatState.RecordError("job_attempt_failed");
            var code = exception is JobExecutionException execution ? execution.Code
				: exception is RobloxSharedBudgetDeferredException deferred ? deferred.ReasonCode : SafeCode(exception);
			var retryable = exception is JobExecutionException expected ? expected.Retryable : exception is not (ArgumentException or JsonException);
			TimeSpan retryDelay = TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, lease.AttemptCount) * 5));
			if (retryNotBeforeUtc is { } retryAt)
			{
				TimeSpan providerDelay = retryAt - clock.GetUtcNow().UtcDateTime;
				if (providerDelay > TimeSpan.FromDays(1))
				{
					// The queue permits at most one day per retry. Never shorten a longer provider cooldown.
					retryable = false;
					code = "source_retry_after_exceeds_job_budget";
				}
				else if (providerDelay > retryDelay)
				{
					retryDelay = providerDelay;
				}
			}
			await queue.FailOrRetryAsync(lease.JobId, lease.LeaseToken, code, retryable,
				retryDelay, stoppingToken);
			logger.LogWarning("Job {JobId} attempt {Attempt} ended with {ErrorCode}; retryable {Retryable}", lease.JobId, lease.AttemptCount, code, retryable);
		}
		finally
		{
			await heartbeatStop.CancelAsync();
			try
			{
				await heartbeat;
			}
			catch (OperationCanceledException) when (heartbeatStop.IsCancellationRequested)
			{
			}
		}
	}

	private async Task RenewLeaseAsync(JobLease lease, CancellationTokenSource operation, CancellationToken cancellationToken)
	{
		try
		{
			while (cancellationToken.IsCancellationRequested == false)
			{
				await Task.Delay(TimeSpan.FromSeconds(30), clock, cancellationToken);
				await using var scope = scopes.CreateAsyncScope();
				if (await scope.ServiceProvider.GetRequiredService<IJobQueue>().RenewAsync(lease.JobId, lease.LeaseToken, settings.LeaseDuration, null, cancellationToken) == false)
				{
					await operation.CancelAsync();
					return;
				}
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
		catch (Exception exception)
		{
			heartbeatState.RecordError("lease_renew_failed");
            logger.LogWarning(exception, "Unable to renew lease for {JobId}", lease.JobId);
			await operation.CancelAsync();
		}
	}


	private static string SafeCode(Exception exception) => exception.Message is
		"analysis_game_capacity_exceeded" or "analysis_observation_capacity_exceeded" or "analysis_inputs_expired"
		? exception.Message : "job_execution_failed";
}
