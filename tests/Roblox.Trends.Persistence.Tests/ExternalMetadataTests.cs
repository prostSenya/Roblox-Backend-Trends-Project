using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ExternalMetadataTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private const string VideoId = "AbCdEfGhI_1";
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task FreshMetadataIsPreciseAndOlderUnversionedOrIdenticalResponsesCannotReplaceItOrRenewRetention()
	{
		await using var db = fixture.CreateContext();
		DateTime observed = Now().AddMinutes(-1);
		SourceEntity source = Entity(observed);
		await SaveAsync(db, source);
		ExternalEntityRow first = await db.ExternalEntities.AsNoTracking().SingleAsync();
		await SaveAsync(db, source);
		await SaveAsync(db, source with { Name = "Older", ChannelId = "older", MetadataObservedAtUtc = observed.AddMinutes(-1) });
		await SaveAsync(db, new SourceEntity(VideoId, "video", "Unversioned", null));
		ExternalEntityRow actual = await db.ExternalEntities.AsNoTracking().SingleAsync();
		Assert.Equal("Current title", actual.Title);
		Assert.Equal(source.CreatedAtUtc, actual.PublishedAtUtc);
		Assert.Equal("UC_channel", actual.ChannelId);
		Assert.Equal(observed, actual.MetadataObservedAtUtc);
		Assert.Equal(source.MetadataProvenance, actual.MetadataProvenance);
		Assert.Equal(first.PersistedAtUtc, actual.PersistedAtUtc);
		Assert.Equal(first.ExpiresAtUtc, actual.ExpiresAtUtc);
		ExternalContentDto content = Assert.Single((await new PostgresContentClassification(db).ReadContentAsync(new PageQuery(), "youtube", default)).Value!.Items);
		Assert.Equal(actual.PublishedAtUtc, content.PublishedAtUtc);
		Assert.Equal(actual.ChannelId, content.ChannelId);
		Assert.Equal(actual.MetadataObservedAtUtc, content.MetadataObservedAtUtc);
		Assert.Equal(actual.MetadataProvenance, content.MetadataProvenance);
		await SaveAsync(db, source with { Name = "Newer", ChannelId = "UC_reassigned", MetadataObservedAtUtc = observed.AddSeconds(1) });
		actual = await db.ExternalEntities.AsNoTracking().SingleAsync();
		Assert.Equal("Newer", actual.Title);
		Assert.Equal("UC_reassigned", actual.ChannelId);
		Assert.Equal(first.ExpiresAtUtc, actual.ExpiresAtUtc);
	}

	[Fact]
	public async Task EqualTimestampConflictingMetadataRollsBackAndDoesNotCompleteJob()
	{
		await using var db = fixture.CreateContext();
		SourceEntity source = Entity(Now().AddMinutes(-1).AddTicks(1));
		await SaveAsync(db, source);
		JobLease lease = await ClaimAsync(db);
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new PostgresExternalCollectionStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, "youtube",
				[source with { ChannelId = "UC_conflict" }], [], default));
		Assert.Equal("external_metadata_identity_conflict", error.Code);
		Assert.Equal("UC_channel", (await db.ExternalEntities.AsNoTracking().SingleAsync()).ChannelId);
		Assert.Equal("running", (await db.Jobs.AsNoTracking().SingleAsync(row => row.JobId == lease.JobId)).Status);
	}

	[Theory]
	[InlineData("future")]
	[InlineData("local")]
	[InlineData("channel")]
	public async Task InvalidMetadataIsRejectedBeforeWriting(string kind)
	{
		await using var db = fixture.CreateContext();
		SourceEntity entity = Entity(Now().AddMinutes(-1));
		entity = kind switch
		{
			"future" => entity with { MetadataObservedAtUtc = Now().AddDays(1) },
			"local" => entity with { CreatedAtUtc = DateTime.SpecifyKind(Now(), DateTimeKind.Unspecified) },
			_ => entity with { ChannelId = "bad\nchannel" }
		};
		await Assert.ThrowsAsync<ArgumentException>(() => SaveAsync(db, entity));
		Assert.Empty(await db.ExternalEntities.ToArrayAsync());
	}

	[Fact]
	public async Task ExpiredMetadataIsReplacedWithoutReusingOldMetadata()
	{
		await using var db = fixture.CreateContext();
		await SaveAsync(db, Entity(Now().AddMinutes(-1)));
		ExternalEntityRow old = await db.ExternalEntities.AsNoTracking().SingleAsync();
		DateTime persisted = Now().AddDays(-46);
		DateTime expiry = persisted.AddDays(45);
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE external_entities SET persisted_at_utc = {persisted}, expires_at_utc = {expiry} WHERE id = {old.Id}");
		await SaveAsync(db, new SourceEntity(VideoId, "video", "New legacy response", null));
		ExternalEntityRow actual = await db.ExternalEntities.AsNoTracking().SingleAsync();
		Assert.Null(actual.PublishedAtUtc);
		Assert.Null(actual.ChannelId);
		Assert.Null(actual.MetadataObservedAtUtc);
		Assert.Null(actual.MetadataProvenance);
		Assert.True(actual.PersistedAtUtc > old.PersistedAtUtc);
		Assert.Equal(actual.PersistedAtUtc.AddDays(45), actual.ExpiresAtUtc);
	}

	[Fact]
	public async Task AdditiveMigrationPreservesLegacyDataWithoutInventedMetadata()
	{
		await using var db = fixture.CreateContext();
		string previous = db.Database.GetMigrations().Single(name => name.EndsWith("ContentClassificationReview", StringComparison.Ordinal));
		await db.GetService<IMigrator>().MigrateAsync(previous);
		Guid id = Guid.NewGuid();
		await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO external_entities (id, source_id, external_entity_id, entity_kind, title, persisted_at_utc, expires_at_utc) VALUES ({id}, 'youtube', {VideoId}, 'video', 'Legacy title', statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours')");
		await db.Database.MigrateAsync();
		ExternalEntityRow actual = await db.ExternalEntities.AsNoTracking().SingleAsync();
		Assert.Equal("Legacy title", actual.Title);
		Assert.Null(actual.PublishedAtUtc);
		Assert.Null(actual.ChannelId);
		Assert.Null(actual.MetadataObservedAtUtc);
		Assert.Null(actual.MetadataProvenance);
	}

	private static DateTime Now() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static SourceEntity Entity(DateTime observed) => new(VideoId, "video", "Current title", "https://www.youtube.com/watch?v=" + VideoId,
		CreatedAtUtc: observed.AddDays(-2), ChannelId: "UC_channel", MetadataObservedAtUtc: observed,
		MetadataProvenance: "https://www.googleapis.com/youtube/v3/videos#snippet");
	private static async Task SaveAsync(TrendsDbContext db, SourceEntity entity)
	{
		JobLease lease = await ClaimAsync(db);
		Assert.True(await new PostgresExternalCollectionStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, "youtube", [entity], [], default));
	}
	private static async Task<JobLease> ClaimAsync(TrendsDbContext db)
	{
		var queue = new PostgresJobQueue(db);
		await new ExternalCollectionJobs(queue, new PostgresJobReader(db)).CreateAsync("youtube", new ExternalCollectionRequestDto([VideoId], null), default);
		return Assert.IsType<JobLease>(await queue.ClaimAsync(["source_collection"], "youtube", "metadata-tests", TimeSpan.FromMinutes(5), default));
	}
}
