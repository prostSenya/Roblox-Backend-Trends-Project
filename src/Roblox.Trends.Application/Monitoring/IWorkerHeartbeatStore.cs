namespace Roblox.Trends.Application.Monitoring;

/// <summary>Durable evidence of a worker process, independent of job lease renewal.
/// These writes never claim/requeue a job or change scheduler controls.</summary>
public interface IWorkerHeartbeatStore
{
    Task PulseAsync(WorkerHeartbeatPulse pulse, CancellationToken cancellationToken);
    Task StopAsync(Guid instanceId, CancellationToken cancellationToken);
}

public sealed record WorkerHeartbeatPulse(Guid InstanceId, string Role, string? SourceId,
    DateTime StartedAtUtc, DateTime? LastSuccessfulCycleUtc, DateTime? LastSuccessfulWorkUtc,
    string? LastErrorCode);
