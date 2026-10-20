using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Separate producer: remains active even if the collection queue is empty.
/// It never proves data freshness and does not renew job leases.</summary>
public sealed class WorkerHeartbeatReporter(IServiceScopeFactory scopes, WorkerSettings settings,
    WorkerHeartbeatState state, TimeProvider clock, ILogger<WorkerHeartbeatReporter> logger)
    : BackgroundService
{
    public const int IntervalSeconds = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var facts = state.Read();
                    await scope.ServiceProvider.GetRequiredService<IWorkerHeartbeatStore>()
                        .PulseAsync(new WorkerHeartbeatPulse(state.InstanceId, settings.Role,
                            settings.Role == "collection" ? settings.SourceId : null,
                            state.StartedAtUtc, facts.CycleUtc, facts.WorkUtc,
                            facts.ErrorCode), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Worker heartbeat persistence failed for role {Role}", settings.Role);
                }
                await Task.Delay(TimeSpan.FromSeconds(IntervalSeconds), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            // Best effort graceful exit; a crash/kill is recognized by the stale timestamp.
            // Do not block shutdown indefinitely when PostgreSQL is unavailable.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IWorkerHeartbeatStore>()
                    .StopAsync(state.InstanceId, timeout.Token);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Unable to mark worker heartbeat stopped");
            }
        }
    }
}
