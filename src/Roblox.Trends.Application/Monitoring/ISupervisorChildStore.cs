namespace Roblox.Trends.Application.Monitoring;

/// <summary>A locally-owned process roster: only the process which starts child workers
/// may send these observations. Operator role hints alone never become owner proof.</summary>
public interface ISupervisorChildStore
{
    Task PulseAsync(SupervisorChildPulse pulse, CancellationToken cancellationToken);
    Task StopOwnerAsync(Guid ownerId, CancellationToken cancellationToken);
}

public sealed record SupervisorChildPulse(Guid OwnerId, Guid ChildId, string Role,
    string? SourceId, int ProcessId, bool ProcessExited);
