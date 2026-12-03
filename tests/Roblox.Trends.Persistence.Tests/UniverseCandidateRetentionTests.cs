using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class UniverseCandidateRetentionTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ExpiredCampaignIsInvisibleBeforeCleanupAndRemovedByTheOrdinaryCleanup()
	{
		await using var db = fixture.CreateContext();
		await db.Database.ExecuteSqlRawAsync("""
			INSERT INTO universe_scan_candidates (universe_id, status, reason, policy_version,
			    first_observed_at_utc, next_evaluation_at_utc, persisted_at_utc, expires_at_utc)
			VALUES (94, 'probation', 'test', 'test',
			    statement_timestamp() - INTERVAL '46 days', statement_timestamp() - INTERVAL '1 day',
			    statement_timestamp() - INTERVAL '46 days', statement_timestamp() - INTERVAL '1 day');
			""");
		Assert.Equal(0, (await new PostgresUniverseCandidateRegistry(db, TimeProvider.System).RunOnceAsync(default)).Evaluated);
		Assert.Equal(0, (await new PostgresCatalogStatisticsScheduler(db, new PostgresJobQueue(db), TimeProvider.System)
			.RunOnceAsync(false, true, default)).ConsideredGames);
		IReadOnlyDictionary<string, int> deleted = await new PostgresRetentionCleanup(db).DeleteExpiredAsync(10, default);
		Assert.Equal(1, deleted["universe_scan_candidates"]);
		Assert.Equal(0, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(10, default))["universe_scan_candidates"]);
	}
}
