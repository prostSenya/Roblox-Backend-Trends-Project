using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Persistence;

public interface ISnapshotStore
{
	Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken);
	Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto snapshot, DateTime inputsExpireAtUtc, string inputsJson, CancellationToken cancellationToken);
}
