namespace Roblox.Trends.Infrastructure.Cache;

public interface ISnapshotVisibilityReader
{
	Task<DateTime?> GetExpiresAtUtcAsync(Guid snapshotId, CancellationToken cancellationToken);
}
