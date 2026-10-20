using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Worker;

/// <summary>
/// Explicitly invoked daily capture; never scheduled by Charts or Discovery workers.
/// No Roblox HTTP requests are issued by this role.
/// </summary>
public sealed class TrendLifecycleOneShotWorker(
    IServiceScopeFactory scopes, IConfiguration configuration,
    IHostApplicationLifetime lifetime, ILogger<TrendLifecycleOneShotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            string type = configuration["Worker:LifecycleOnce:LabelType"] ?? "mechanic";
            string metric = configuration["Worker:LifecycleOnce:Metric"] ?? "visits";
            int days = configuration.GetValue("Worker:LifecycleOnce:Days", 3);
            if (type is not ("mechanic" or "theme") || metric is not ("visits" or "ccu")
                || !GameGrowthPolicy.PeriodsInDays.Contains(days))
                throw new InvalidOperationException("Capture parameters: labelType mechanic|theme, metric visits|ccu, days 1|3|7.");
            await using var scope = scopes.CreateAsyncScope();
            TrendLifecycleCaptureResult result = await scope.ServiceProvider
                .GetRequiredService<ITrendLifecycleStore>().CaptureAsync(type, metric, days, stoppingToken);
            logger.LogInformation("Task 20 lifecycle capture: {Status}, {DayUtc}, {Labels} labels, {Reason}",
                result.Status, result.DayUtc, result.Labels, result.Reason);
            if (result.Status == "not_captured") Environment.ExitCode = 1;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Lifecycle capture cancelled.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Task 20 lifecycle capture failed.");
            Environment.ExitCode = 1;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }
}
