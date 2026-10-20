using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Worker;

/// <summary>Opt-in .NET replacement/adapter for launcher ownership, NOT automatically
/// attached to an external Go launcher. It starts workers and attests only its children.
/// A silent owner cannot prove child absence; alerts require fresh owner pulses.</summary>
public sealed class WorkerProcessSupervisor(IConfiguration config, IServiceScopeFactory scopes,
    TimeProvider clock, IHostApplicationLifetime lifetime,
    ILogger<WorkerProcessSupervisor> logger) : BackgroundService
{
    private sealed record Child(Process Process, Guid InstanceId, string Role, string? SourceId);
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly List<Child> _children = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue<bool>("Supervisor:Enabled"))
            throw new InvalidOperationException("Supervisor:Enabled=true must be explicitly set.");
        var children = config.GetSection("Supervisor:Children").GetChildren().ToArray();
        if (children.Length is < 1 or > 8)
            throw new InvalidOperationException("Supervisor:Children must contain 1..8 owned workers.");

        try
        {
            foreach (var item in children)
            {
                string role = item["Role"] ?? "";
                string source = item["SourceId"] ?? "roblox";
                string filename = item["FileName"] ?? "";
                string arguments = item["Arguments"] ?? "";
                if (role is not ("collection" or "scheduler" or "cleanup" or "analysis" or "export") ||
                    string.IsNullOrWhiteSpace(filename) || arguments.Length > 2048 ||
                    (role == "collection" && source is not ("roblox" or "youtube" or "tiktok" or "google_trends" or "wordstat")))
                    throw new InvalidOperationException("Invalid supervisor child configuration.");
                if (_children.Any(c => c.Role == role && c.SourceId == (role == "collection" ? source : null)))
                    throw new InvalidOperationException("Duplicate supervisor child role/source.");
                Guid instanceId = Guid.NewGuid();
                var start = new ProcessStartInfo(filename, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                start.Environment["Worker__Role"] = role;
                start.Environment["Worker__SourceId"] = source;
                start.Environment["Worker__InstanceId"] = instanceId.ToString("D");
                Process process = Process.Start(start)
                    ?? throw new InvalidOperationException("Unable to start supervised worker.");
                _children.Add(new Child(process, instanceId, role,
                    role == "collection" ? source : null));
            }
            while (!stoppingToken.IsCancellationRequested)
            {
                await using var scope = scopes.CreateAsyncScope();
                ISupervisorChildStore store = scope.ServiceProvider.GetRequiredService<ISupervisorChildStore>();
                foreach (Child child in _children)
                {
                    await store.PulseAsync(new SupervisorChildPulse(_ownerId, child.InstanceId,
                        child.Role, child.SourceId, child.Process.Id, child.Process.HasExited), stoppingToken);
                }
                await Task.Delay(TimeSpan.FromSeconds(20), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogError(error, "Supervised worker ownership loop failed");
            lifetime.StopApplication();
        }
        finally
        {
            // These processes are owned by this optional supervisor. Stopping it
            // deliberately stops its children, not unrelated system workers.
            foreach (Child child in _children)
            {
                try
                {
                    if (!child.Process.HasExited) child.Process.Kill(entireProcessTree: true);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not stop owned child {Role}", child.Role);
                }
                finally { child.Process.Dispose(); }
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ISupervisorChildStore>()
                    .StopOwnerAsync(_ownerId, timeout.Token);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Unable to finalize supervisor scope"); }
        }
    }
}
