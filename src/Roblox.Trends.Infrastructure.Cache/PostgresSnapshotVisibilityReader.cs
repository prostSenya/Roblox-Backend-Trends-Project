using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Infrastructure.Persistence;

namespace Roblox.Trends.Infrastructure.Cache;

public sealed class PostgresSnapshotVisibilityReader(TrendsDbContext db) : ISnapshotVisibilityReader
{
	public Task<DateTime?> GetExpiresAtUtcAsync(Guid snapshotId, CancellationToken cancellationToken) =>
		db.AnalysisSnapshots.AsNoTracking()
			.Where(row => row.SnapshotId == snapshotId)
			.Select(row => (DateTime?)row.ExpiresAtUtc)
			.SingleOrDefaultAsync(cancellationToken);
}
