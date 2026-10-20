using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>
/// Opt-in incident evaluation hosted independently from Scheduler job creation.
/// PostgreSQL serializes concurrent evaluators, including the manual alerts_once role.
/// Failed evaluations are logged, not interpreted as evidence of healthy monitoring.
/// </summary>
public sealed class MonitoringAlertsPeriodicWorker(
	IServiceScopeFactory scopes,
	WorkerSettings settings,
	TimeProvider clock,
	ILogger<MonitoringAlertsPeriodicWorker> logger) : BackgroundService
{
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		logger.LogInformation("Task 56 automatic incident evaluation enabled; cadence {Interval}",
			settings.AutomaticAlertInterval);

		while (stoppingToken.IsCancellationRequested == false)
		{
			try
			{
				await using var scope = scopes.CreateAsyncScope();
				MonitoringAlertEvaluation result = await scope.ServiceProvider
					.GetRequiredService<IMonitoringAlertStore>()
					.EvaluateOnceAsync(stoppingToken);

				if (result.Status != "completed")
				{
					logger.LogWarning(
						"Task 56 incident evaluation incomplete: status {Status}, reason {Reason}",
						result.Status, result.Reason);
				}
				else if (result.Opened > 0 || result.Resolved > 0 || result.Unverified > 0)
				{
					logger.LogInformation(
						"Task 56 incident evaluation: opened {Opened}, resolved {Resolved}, unverified {Unverified}, confirmed {Confirmed}",
						result.Opened, result.Resolved, result.Unverified, result.Confirmed);
				}
				else
				{
					logger.LogDebug("Task 56 incident evaluation completed: candidates {Candidates}", result.Candidates);
				}
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception exception)
			{
				// Do not stop collection/scheduler work when PostgreSQL is unavailable
				// or when a migration has not yet been applied. No fabricated recovery.
				logger.LogError(exception, "Task 56 automatic incident evaluation failed");
			}

			try
			{
				await Task.Delay(settings.AutomaticAlertInterval, clock, stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
		}
	}
}
