using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Opt-in, isolated DB-only alert evaluation; never part of normal Scheduler.</summary>
public sealed class MonitoringAlertsOneShotWorker(
    IServiceScopeFactory scopes, IHostApplicationLifetime lifetime,
    ILogger<MonitoringAlertsOneShotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            MonitoringAlertEvaluation result = await scope.ServiceProvider
                .GetRequiredService<IMonitoringAlertStore>()
                .EvaluateOnceAsync(stoppingToken);
            logger.LogInformation("Task 56 alert evaluation {Status}: candidates={Candidates}, opened={Opened}, confirmed={Confirmed}, resolved={Resolved}, unverified={Unverified}, reason={Reason}",
                result.Status, result.Candidates, result.Opened, result.Confirmed,
                result.Resolved, result.Unverified, result.Reason);
            if (result.Status != "completed") Environment.ExitCode = 1;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Alert evaluation cancelled.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Alert evaluation failed.");
            Environment.ExitCode = 1;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }
}
