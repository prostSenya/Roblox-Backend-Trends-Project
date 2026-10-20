using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ModelSnapshotTests
{
	[Fact]
	public void CurrentModelMatchesMigrationSnapshotWithoutDatabaseConnection()
	{
		var options = new DbContextOptionsBuilder<TrendsDbContext>()
			.UseNpgsql("Host=127.0.0.1;Database=unused_snapshot_check;Username=unused;Password=unused")
			.Options;
		using var db = new TrendsDbContext(options, TimeProvider.System);

		Assert.False(db.Database.HasPendingModelChanges());
	}
}
