namespace Roblox.Trends.Application.Monitoring;

public interface ISchedulerControlStore
{
    Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken);
    /// <summary>Returns null if the expected revision no longer matches.</summary>
    Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update, CancellationToken cancellationToken);
}
