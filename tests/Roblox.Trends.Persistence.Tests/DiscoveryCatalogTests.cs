using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DiscoveryCatalogTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task SourceNeutralIngestionMergesOriginsWithoutOverwritingAnyProvenance()
	{
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		DateTime fetched = DateTime.UtcNow.AddMinutes(-1);
		var search = Origin(101, "roblox_search", "search:cat", fetched) with
		{
			QueryText = "cat", GeneratorVersion = "queries-v1", Position = 2,
			RequestedContextJson = "{\"language\":\"en\"}"
		};
		var recommended = Origin(101, "roblox_recommendations", "recommendations:seed:101", fetched) with
		{
			SeedUniverseId = 25, Depth = 1, PathJson = "[25,101]"
		};
		Assert.Equal(2, await catalog.IngestAsync([search, recommended], null, default));
		Assert.Equal(0, await catalog.IngestAsync([search, recommended], null, default));
		var candidates = await catalog.ListCandidatesAsync(10, null, default);
		var candidate = Assert.Single(candidates);
		Assert.Equal(101, candidate.UniverseId);
		Assert.Equal(2, candidate.OriginCount);
		var origins = await catalog.GetOriginsAsync(101, 10, default);
		Assert.Contains(origins, origin => origin.QueryText == "cat" && origin.Position == 2);
		Assert.Contains(origins, origin => origin.SeedUniverseId == 25 && origin.Depth == 1);
		var counts = await catalog.CountAsync(fetched.AddSeconds(-1), fetched.AddSeconds(1), default);
		Assert.Equal(1, counts.RetainedCandidates);
		Assert.Equal(1, counts.NewlySeenWithinRetainedEvidence);
		Assert.Empty(await db.Games.AsNoTracking().ToArrayAsync());
		Assert.Empty(await db.GameObservations.AsNoTracking().ToArrayAsync());
	}

	[Fact]
	public async Task ConcurrentIngestionPreservesOneCandidateAndAllIndependentOrigins()
	{
		DateTime fetched = DateTime.UtcNow.AddMinutes(-1);
		Task<int>[] writes = Enumerable.Range(0, 8).Select(async index =>
		{
			await using var db = fixture.CreateContext();
			var catalog = new PostgresDiscoveryCatalog(db);
			return await catalog.IngestAsync([Origin(202, "roblox_search", $"query:{index}", fetched)], null, default);
		}).ToArray();
		Assert.Equal(8, (await Task.WhenAll(writes)).Sum());
		await using var readDb = fixture.CreateContext();
		var candidates = await new PostgresDiscoveryCatalog(readDb).ListCandidatesAsync(10, null, default);
		Assert.Equal(8, Assert.Single(candidates).OriginCount);
	}

	[Fact]
	public async Task ExpiredCandidateRowDoesNotCascadeDeleteYoungerEvidence()
	{
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		DateTime fetched = DateTime.UtcNow.AddMinutes(-1);
		Assert.Equal(1, await catalog.IngestAsync([Origin(303, "roblox_search", "source:new", fetched)], null, default));
		await db.Database.ExecuteSqlRawAsync("DELETE FROM discovery_candidates WHERE universe_id = 303");
		await db.Database.ExecuteSqlRawAsync("""
			INSERT INTO discovery_candidates (universe_id, persisted_at_utc, expires_at_utc)
			VALUES (303, clock_timestamp() - INTERVAL '46 days', clock_timestamp() - INTERVAL '2 days')
			""");
		Assert.Equal(1, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(100, default))["discovery_candidates"]);
		var retained = Assert.Single(await catalog.ListCandidatesAsync(10, null, default));
		Assert.Equal(303, retained.UniverseId);
		Assert.Null(retained.CandidatePersistedAtUtc);
		Assert.Single(await catalog.GetOriginsAsync(303, 10, default));
	}

	[Fact]
	public async Task LateReplayCannotGrantMoreThan45DaysToOldEvidence()
	{
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		DateTime fetched = DateTime.UtcNow.AddDays(-44);
		// JSON timestamps are rounded to PostgreSQL's microsecond precision before retention is calculated.
		fetched = fetched.AddTicks(-(fetched.Ticks % TimeSpan.TicksPerMicrosecond));
		Assert.Equal(1, await catalog.IngestAsync([Origin(404, "roblox_search", "old-but-retained", fetched)], null, default));
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var command = new NpgsqlCommand("SELECT expires_at_utc FROM discovery_origins WHERE universe_id = 404", connection);
		DateTime expiry = (DateTime)(await command.ExecuteScalarAsync())!;
		Assert.True(expiry <= fetched.AddDays(45));
		Assert.True(expiry > DateTime.UtcNow);
		Assert.Equal(0, await catalog.IngestAsync([Origin(405, "roblox_search", "older-than-45", DateTime.UtcNow.AddDays(-46))], null, default));
		Assert.DoesNotContain(await catalog.ListCandidatesAsync(20, null, default), row => row.UniverseId == 405);
	}

	[Fact]
	public async Task LegacyRunCompletionImportsAndReplayingSameRunIsIdempotent()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		await queue.EnqueueAsync(new("roblox_discovery", "{}", "roblox"), default);
		JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["roblox_discovery"], "roblox", "catalog-test", TimeSpan.FromMinutes(1), default));
		DateTime fetched = DateTime.UtcNow.AddSeconds(-1);
		var charts = new[]
		{
			new RobloxDiscoveryChartDto("top-trending", "Trending", "available", "returned_slice_no_pagination", null,
				"device=all,country=all", fetched, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1,
				null, false, [new RobloxDiscoveryGameDto(88, 101, 1, "Game", 4, 3, 1, "Action", false)]),
			new RobloxDiscoveryChartDto("up-and-coming", "Up", "available", "returned_slice_no_pagination", null,
				"device=all,country=all", fetched, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1,
				null, false, [new RobloxDiscoveryGameDto(88, 101, 1, "Game", 4, 3, 1, "Action", false)])
		};
		var run = new RobloxDiscoveryRunDto(lease.JobId, "roblox", "roblox-charts-v1.0", "all", "all",
			fetched.AddSeconds(-1), fetched, "completed", charts, [88]);
		var runStore = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await runStore.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		var catalog = new PostgresDiscoveryCatalog(db);
		Assert.Equal(2, Assert.Single(await catalog.ListCandidatesAsync(10, null, default)).OriginCount);
		Assert.Equal(0, await catalog.ImportRetainedChartsAsync(10, default));
		await db.Database.ExecuteSqlRawAsync("DELETE FROM discovery_catalog_imports WHERE run_id = {0}", lease.JobId);
		Assert.Equal(1, await catalog.ImportRetainedChartsAsync(10, default));
		Assert.Equal(2, Assert.Single(await catalog.ListCandidatesAsync(10, null, default)).OriginCount);
		Assert.True(await db.RobloxDiscoveryRuns.AsNoTracking().AnyAsync());
	}

	[Fact]
	public async Task InvalidSourceNeutralEvidenceIsRejectedWithoutDatabaseWrites()
	{
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		var invalid = Origin(101, "roblox_search", "bad", DateTime.UtcNow) with { EvidenceJson = "{" };
		await Assert.ThrowsAsync<ArgumentException>(() => catalog.IngestAsync([invalid], null, default));
		Assert.Empty(await catalog.ListCandidatesAsync(10, null, default));
	}

	private static DiscoveryOrigin Origin(long universeId, string source, string label, DateTime fetched)
	{
		string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(label))).ToLowerInvariant();
		return new DiscoveryOrigin(universeId, source, key, fetched, "{\"confidence\":\"observed\"}");
	}
}
