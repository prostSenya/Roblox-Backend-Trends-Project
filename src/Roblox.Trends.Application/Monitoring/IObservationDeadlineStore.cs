namespace Roblox.Trends.Application.Monitoring;

/// <summary>Record a due contract in the same transaction as a real collection job enqueue.
/// Disabled by default. This contract never derives a deadline from candidate.next_due.</summary>
public interface IObservationDeadlineStore
{
    Task RecordScheduledAsync(Guid jobId, long universeId, string scheduleSource,
        CancellationToken cancellationToken);
}
