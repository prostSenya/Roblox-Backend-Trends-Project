using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Worker;

/// <summary>Explicit opt-in executor; one finite page per pass, round-robin between enabled families.</summary>
public sealed class DiscoveryPeriodicWorker(
	IServiceScopeFactory scopes, PeriodicResearchSettings research, WorkerSettings settings,
	WorkerHeartbeatState heartbeat, TimeProvider clock, ILogger<DiscoveryPeriodicWorker> logger) : BackgroundService
{
	private readonly string _owner = $"research83:{Environment.ProcessId}:{Guid.NewGuid():N}";
	private readonly string[] _sources = new[] { "roblox_search", "roblox_recommendations", "roblox_developer" }
		.Where(source => PeriodicDiscoveryPolicy.IsEnabled(source, research.Discovery)).ToArray();
	private int _nextSource;

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		if (_sources.Length == 0)
		{
			return;
		}
		while (stoppingToken.IsCancellationRequested == false)
		{
			heartbeat.RecordCycle();
			string source = _sources[_nextSource++ % _sources.Length];
			// Keep the cursor bounded for a long-running process.
			_nextSource %= _sources.Length;
			try
			{
				await ExecutePageAsync(source, stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception exception)
			{
				heartbeat.RecordError("worker_loop_failed");
				logger.LogError(exception, "Periodic source {Source} iteration failed; the next family remains eligible", source);
			}
			try
			{
				await Task.Delay(settings.PollInterval, clock, stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
		}
	}

	private async Task ExecutePageAsync(string sourceId, CancellationToken stoppingToken)
	{
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60), clock);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadline.Token);
		await using var scope = scopes.CreateAsyncScope();
		var queue = scope.ServiceProvider.GetRequiredService<IDiscoveryWorkQueue>();
		DiscoveryWorkLease? lease = null;
		// Execute only approved recurring occurrences. A family-wide claim could activate
		// an unrelated manually staged plan or create a historical catch-up stream.
		foreach (DiscoveryWorkPlan plan in PeriodicDiscoveryPolicy.ActivePlans(sourceId, research.Discovery, clock.GetUtcNow().UtcDateTime))
		{
			lease = await queue.ClaimPlanAsync(plan.PlanKey, sourceId, _owner, settings.LeaseDuration, operation.Token);
			if (lease is not null)
			{
				break;
			}
		}
		if (lease is null)
		{
			return;
		}
		try
		{
			DiscoveryPageResult page = sourceId == "roblox_developer"
				? await scope.ServiceProvider.GetRequiredService<RobloxCreatorGamesLivePageClient>().FetchAsync(lease.Work, operation.Token)
				: await scope.ServiceProvider.GetRequiredService<RobloxDiscoveryLivePageClient>().FetchAsync(lease.Work, operation.Token);
			DiscoveryCommitResult committed = await queue.CompletePageAsync(lease, page, operation.Token);
			logger.LogInformation("Periodic source {Source} job {JobId}: owned {Owned}, origins {Origins}, continuations {Continuations}, truncated {Truncated}",
				sourceId, lease.Job.JobId, committed.Owned, committed.NewOrigins, committed.NewWorkItems, committed.Truncated);
			if (committed.Owned)
			{
				heartbeat.RecordWork();
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception exception)
		{
			bool retryable = exception is RobloxSharedBudgetDeferredException or HttpRequestException or OperationCanceledException
				|| exception is DiscoveryLiveHttpException { StatusCode: >= 500 };
			string reason = exception switch
			{
				RobloxSharedBudgetDeferredException => "discovery_budget_deferred",
				DiscoverySourceContractException or JsonException or ArgumentException => "discovery_invalid_contract",
				DiscoveryLiveHttpException => "discovery_http_error",
				OperationCanceledException => "discovery_timeout",
				HttpRequestException => "discovery_network_error",
				_ => "discovery_execution_failed"
			};
			TimeSpan retryDelay = TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, lease.Job.AttemptCount) * 5));
			if (exception is RobloxSharedBudgetDeferredException { RetryAtUtc: { } retryAt })
			{
				TimeSpan providerDelay = retryAt - clock.GetUtcNow().UtcDateTime;
				if (providerDelay > TimeSpan.FromDays(1))
				{
					retryable = false;
					reason = "source_retry_after_exceeds_job_budget";
				}
				else if (providerDelay > retryDelay)
				{
					retryDelay = providerDelay;
				}
			}
			await scope.ServiceProvider.GetRequiredService<IJobQueue>().FailOrRetryAsync(
				lease.Job.JobId, lease.Job.LeaseToken, reason, retryable, retryDelay, stoppingToken);
			heartbeat.RecordError("job_attempt_failed");
			logger.LogWarning("Periodic source {Source} job {JobId}: {Reason}, retryable {Retryable}", sourceId, lease.Job.JobId, reason, retryable);
		}
	}
}
