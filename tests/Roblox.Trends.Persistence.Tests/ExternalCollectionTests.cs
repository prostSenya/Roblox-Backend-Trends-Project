using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Adapters.YouTube;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ExternalCollectionTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private const string VideoId = "AbCdEfGhI_1";
	private const string OtherVideoId = "AbCdEfGhI_2";

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task DurablePipelinePersistsRealMetadataPreciseCountsAndCompletedStatus()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var source = new FakeSource(now);
		var handler = new ExternalCollectionJobHandler([source], new PostgresExternalCollectionStore(db), clock);

		Assert.True(await handler.ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		ExternalEntityRow entity = Assert.Single(await db.ExternalEntities.ToListAsync());
		ExternalObservationRow[] observations = await db.ExternalObservations.OrderBy(row => row.MetricKey).ToArrayAsync();
		var status = await new ExternalCollectionJobs(new PostgresJobQueue(db), new PostgresJobReader(db)).GetStatusAsync(lease.JobId, default);

		Assert.Equal(EntityId(), entity.Id);
		Assert.Equal(VideoId, entity.ExternalEntityId);
		Assert.Equal("youtube", entity.SourceId);
		Assert.Equal("video", entity.EntityKind);
		Assert.Equal("Actual title", entity.Title);
		Assert.Equal($"https://www.youtube.com/watch?v={VideoId}", entity.Url);
		Assert.Equal(2, observations.Length);
		Assert.All(observations, observation => Assert.Equal(entity.Id, observation.EntityId));
		Assert.Equal(9007199254740993m, observations.Single(row => row.MetricKey == "views").Value);
		Assert.Equal(0m, observations.Single(row => row.MetricKey == "likes").Value);
		Assert.DoesNotContain(observations, row => row.MetricKey == "comments");
		Assert.Equal("completed", status.Value!.Status);
		Assert.Null(status.Value.ErrorCode);
		Assert.Equal(1, (await db.Jobs.SingleAsync(row => row.JobId == lease.JobId)).Priority);
		Assert.Empty(await db.GameObservations.ToArrayAsync());
		Assert.Equal(VideoId, Assert.Single(source.LastCollection!.ExternalEntityIds));
		Assert.Equal(source.LastCollection.Window.StartUtc, source.LastCollection.Window.EndUtc);
	}

	[Fact]
	public async Task RepeatedCollectionIsIdempotentAndLiveMetadataUpdatesDoNotRenewRetention()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		var source = new FakeSource(now);
		var handler = new ExternalCollectionJobHandler([source], new PostgresExternalCollectionStore(db), clock);
		JobLease first = await CreateAndClaimAsync(db);
		Assert.True(await handler.ExecuteAsync(first, default));
		db.ChangeTracker.Clear();
		ExternalEntityRow original = await db.ExternalEntities.AsNoTracking().SingleAsync();
		source.Title = "Updated actual title";
		JobLease second = await CreateAndClaimAsync(db);

		Assert.True(await handler.ExecuteAsync(second, default));
		db.ChangeTracker.Clear();
		ExternalEntityRow updated = await db.ExternalEntities.AsNoTracking().SingleAsync();

		Assert.Equal("Updated actual title", updated.Title);
		Assert.Equal(original.PersistedAtUtc, updated.PersistedAtUtc);
		Assert.Equal(original.ExpiresAtUtc, updated.ExpiresAtUtc);
		Assert.Equal(2, await db.ExternalObservations.CountAsync());
		source.Title = "Stale owner cannot write this";
		Assert.False(await handler.ExecuteAsync(first, default));
		Assert.Equal("Updated actual title", (await db.ExternalEntities.AsNoTracking().SingleAsync()).Title);
	}

	[Fact]
	public async Task ExpiredMetadataIsReplacedWithANewRetentionLifetime()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.ExternalEntities.Add(new ExternalEntityRow
		{
			Id = EntityId(), SourceId = "youtube", EntityKind = "video", ExternalEntityId = VideoId,
			Title = "Expired title", PersistedAtUtc = now.AddDays(-46), ExpiresAtUtc = now.AddDays(-1)
		});
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		JobLease lease = await CreateAndClaimAsync(db);
		var handler = new ExternalCollectionJobHandler([new FakeSource(now)], new PostgresExternalCollectionStore(db), clock);

		Assert.True(await handler.ExecuteAsync(lease, default));
		ExternalEntityRow current = await db.ExternalEntities.AsNoTracking().SingleAsync();

		Assert.Equal("Actual title", current.Title);
		Assert.True(current.PersistedAtUtc >= now);
		Assert.Equal(current.PersistedAtUtc.AddDays(45), current.ExpiresAtUtc);
		Assert.Single(await db.ExternalEntities.IgnoreQueryFilters().ToArrayAsync());
	}

	[Fact]
	public async Task ObservationConflictRollsBackMetadataChangesAndJobCompletion()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		var source = new FakeSource(now);
		var handler = new ExternalCollectionJobHandler([source], new PostgresExternalCollectionStore(db), clock);
		JobLease first = await CreateAndClaimAsync(db);
		Assert.True(await handler.ExecuteAsync(first, default));
		source.Title = "Conflicting title must roll back";
		source.Views = 10m;
		JobLease second = await CreateAndClaimAsync(db);

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(second, default));

		Assert.Equal("observation_identity_conflict", error.Code);
		Assert.False(error.Retryable);
		Assert.Equal("Actual title", (await db.ExternalEntities.AsNoTracking().SingleAsync()).Title);
		Assert.Equal(9007199254740993m, (await db.ExternalObservations.SingleAsync(row => row.MetricKey == "views")).Value);
		Assert.Equal(2, await db.ExternalObservations.CountAsync());
		Assert.Equal("running", (await new PostgresJobReader(db).GetAsync(second.JobId, default))!.Status);
	}

	[Fact]
	public async Task AForeignLeaseCannotWriteMetadataOrObservations()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var source = new FakeSource(now);
		var handler = new ExternalCollectionJobHandler([source], new PostgresExternalCollectionStore(db), clock);

		Assert.False(await handler.ExecuteAsync(lease with { LeaseToken = Guid.NewGuid() }, default));

		Assert.Empty(await db.ExternalEntities.ToListAsync());
		Assert.Empty(await db.ExternalObservations.ToListAsync());
		Assert.Equal("running", (await new PostgresJobReader(db).GetAsync(lease.JobId, default))!.Status);
	}

	[Fact]
	public async Task MissingYouTubeCredentialsProduceASafeFailedJobWithoutHttpOrFabricatedData()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var handler = new ExternalCollectionJobHandler([new YouTubeSourceAdapter()], new PostgresExternalCollectionStore(db), clock);

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(lease, default));
		Assert.True(await new PostgresJobQueue(db).FailOrRetryAsync(lease.JobId, lease.LeaseToken, error.Code, error.Retryable, TimeSpan.Zero, default));
		var status = await new ExternalCollectionJobs(new PostgresJobQueue(db), new PostgresJobReader(db)).GetStatusAsync(lease.JobId, default);

		Assert.Equal("credentials_not_configured", error.Code);
		Assert.False(error.Retryable);
		Assert.Equal("failed", status.Value!.Status);
		Assert.Equal(error.Code, status.Value.ErrorCode);
		Assert.Empty(await db.ExternalEntities.ToListAsync());
		Assert.Empty(await db.ExternalObservations.ToListAsync());
	}

	[Fact]
	public async Task MissingMetricsPreserveMetadataWithoutCreatingZeroObservations()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var handler = new ExternalCollectionJobHandler([new FakeSource(now) { Views = null }], new PostgresExternalCollectionStore(db), clock);

		Assert.True(await handler.ExecuteAsync(lease, default));

		Assert.Single(await db.ExternalEntities.ToListAsync());
		Assert.Empty(await db.ExternalObservations.ToListAsync());
	}

	[Fact]
	public async Task InvalidRequestsAreRejectedWithoutEnqueueing()
	{
		await using var db = fixture.CreateContext();
		var jobs = new ExternalCollectionJobs(new PostgresJobQueue(db), new PostgresJobReader(db));
		ExternalCollectionRequestDto[] requests =
		[
			new([], null), new(["bad-id"], null), new([VideoId], null, 0), new([VideoId], null, 101),
			new([VideoId, OtherVideoId], null, 1), new([VideoId], "roblox"), new([], new string('q', 257)),
			new([], "roblox\n"), new(Enumerable.Repeat(VideoId, 101).ToArray(), null)
		];

		foreach (ExternalCollectionRequestDto request in requests)
		{
			var result = await jobs.CreateAsync("youtube", request, default);
			Assert.Equal(BackendResultKind.Unavailable, result.Kind);
			Assert.Equal("invalid_external_collection_request", result.ErrorCode);
		}
		Assert.Empty(await db.Jobs.ToListAsync());
	}

	[Theory]
	[InlineData("tiktok", "manual_source_input_required")]
	[InlineData("google_trends", "manual_source_input_required")]
	[InlineData("wordstat", "manual_source_input_required")]
	[InlineData("unknown", "source_not_supported")]
	public async Task ManualAndUnsupportedSourcesAreNotSilentlyScheduled(string sourceId, string code)
	{
		await using var db = fixture.CreateContext();

		var result = await new ExternalCollectionJobs(new PostgresJobQueue(db), new PostgresJobReader(db))
			.CreateAsync(sourceId, new ExternalCollectionRequestDto([VideoId], null), default);

		Assert.Equal(BackendResultKind.Unavailable, result.Kind);
		Assert.Equal(code, result.ErrorCode);
		Assert.Empty(await db.Jobs.ToListAsync());
	}

	[Fact]
	public async Task JobStatusDoesNotExposeOtherJobTypes()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		Guid otherId = await queue.EnqueueAsync(new JobRequest("analysis", "{}"), default);
		var jobs = new ExternalCollectionJobs(queue, new PostgresJobReader(db));

		Assert.Equal(BackendResultKind.NotFound, (await jobs.GetStatusAsync(otherId, default)).Kind);
		var accepted = await jobs.CreateAsync("youtube", new ExternalCollectionRequestDto([], "roblox", 10), default);
		Assert.Equal("queued", (await jobs.GetStatusAsync(accepted.Value!.JobId, default)).Value!.Status);
		JobRow row = await db.Jobs.SingleAsync(job => job.JobId == accepted.Value.JobId);
		using JsonDocument payload = JsonDocument.Parse(row.PayloadJson);
		Assert.Equal("roblox", payload.RootElement.GetProperty("query").GetString());
		Assert.Equal(10, payload.RootElement.GetProperty("limit").GetInt32());
	}

	[Fact]
	public async Task AProviderCannotAttachAnObservationToAnUndiscoveredVideo()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var handler = new ExternalCollectionJobHandler([new FakeSource(now) { ForeignObservation = true }], new PostgresExternalCollectionStore(db), clock);

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(lease, default));

		Assert.Equal("invalid_source_response", error.Code);
		Assert.Empty(await db.ExternalEntities.ToListAsync());
		Assert.Empty(await db.ExternalObservations.ToListAsync());
	}

	[Fact]
	public async Task ObservationReaderReturnsRealMetadataAndServerPaginationAcrossAllThreeMetrics()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var handler = new ExternalCollectionJobHandler([new FakeSource(now) { IncludeComments = true }], new PostgresExternalCollectionStore(db), clock);
		Assert.True(await handler.ExecuteAsync(lease, default));
		var reader = new PostgresExternalObservationReader(db);

		var first = await reader.ReadAsync("youtube", new PageQuery(1, 2), VideoId, default);
		var second = await reader.ReadAsync("youtube", new PageQuery(2, 2), VideoId, default);

		Assert.Equal(3, first.Value!.TotalCount);
		Assert.Equal(3, second.Value!.TotalCount);
		Assert.Equal(2, first.Value.Items.Count);
		Assert.Single(second.Value.Items);
		ExternalObservationListItemDto[] all = first.Value.Items.Concat(second.Value.Items).ToArray();
		Assert.Equal(new[] { "comments", "likes", "views" }, all.Select(item => item.Observation.MetricKey).Order(StringComparer.Ordinal));
		Assert.All(all, item =>
		{
			Assert.Equal("Actual title", item.Title);
			Assert.Equal($"https://www.youtube.com/watch?v={VideoId}", item.Url);
			Assert.Equal("youtube", item.Observation.SourceId);
			Assert.Equal(VideoId, item.Observation.ExternalEntityId);
			Assert.Equal(now, item.Observation.ObservedAtUtc);
		});
		Assert.Equal(0, (await reader.ReadAsync("tiktok", new PageQuery(), null, default)).Value!.TotalCount);
		Assert.Equal(0, (await reader.ReadAsync("youtube", new PageQuery(), OtherVideoId, default)).Value!.TotalCount);
	}

	[Fact]
	public async Task ObservationReaderKeepsLiveObservationsWhenMetadataExpiresAndHidesExpiredObservations()
	{
		DateTime now = GetUtcNow();
		DateTime oldPersisted = now.AddDays(-46);
		DateTime oldExpiry = now.AddDays(-1);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		JobLease lease = await CreateAndClaimAsync(db);
		var handler = new ExternalCollectionJobHandler([new FakeSource(now) { IncludeComments = true }], new PostgresExternalCollectionStore(db), clock);
		Assert.True(await handler.ExecuteAsync(lease, default));
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE external_entities SET persisted_at_utc = {oldPersisted}, expires_at_utc = {oldExpiry} WHERE id = {EntityId()}");
		db.ExternalObservations.Add(new ExternalObservationRow
		{
			Id = Guid.NewGuid(), EntityId = EntityId(), SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
			SourceId = "youtube", ExternalEntityId = VideoId, EntityKind = "video", MetricKey = "views", Value = 1m, UnitScale = "count",
			WindowStartUtc = oldPersisted, WindowEndUtc = oldPersisted, ObservedAtUtc = oldPersisted, CollectedAtUtc = oldPersisted,
			DataQuality = "observed", Provenance = "expired-test", AdapterVersion = "test-v1", PersistedAtUtc = oldPersisted, ExpiresAtUtc = oldExpiry
		});
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		var result = await new PostgresExternalObservationReader(db).ReadAsync("youtube", new PageQuery(), VideoId, default);

		Assert.Equal(3, result.Value!.TotalCount);
		Assert.Equal(3, result.Value.Items.Count);
		Assert.All(result.Value.Items, item =>
		{
			Assert.Equal(string.Empty, item.Title);
			Assert.Null(item.Url);
			Assert.Equal(now, item.Observation.ObservedAtUtc);
		});
		Assert.Equal(4, await db.ExternalObservations.IgnoreQueryFilters().CountAsync());
	}

	private static Guid EntityId() => new(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { "youtube", "video", VideoId })))[..16]);

	private static DateTime GetUtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);

	private static async Task<JobLease> CreateAndClaimAsync(TrendsDbContext db)
	{
		var queue = new PostgresJobQueue(db);
		var jobs = new ExternalCollectionJobs(queue, new PostgresJobReader(db));
		var accepted = await jobs.CreateAsync("youtube", new ExternalCollectionRequestDto([VideoId], null), default);
		Assert.Equal(BackendResultKind.Success, accepted.Kind);
		return Assert.IsType<JobLease>(await queue.ClaimAsync(["source_collection"], "youtube", "external-test", TimeSpan.FromMinutes(5), default));
	}

	private sealed class FixedTimeProvider(DateTime utc) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(utc);
	}

	private sealed class FakeSource(DateTime now) : ITrendSourceAdapter
	{
		public string SourceId => "youtube";
		public string Title { get; set; } = "Actual title";
		public decimal? Views { get; set; } = 9007199254740993m;
		public bool ForeignObservation { get; set; }
		public bool IncludeComments { get; set; }
		public CollectionRequest? LastCollection { get; private set; }

		public Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
		{
			SourceEntity entity = new(VideoId, "video", Title, $"https://www.youtube.com/watch?v={VideoId}", "Channel", CreatedAtUtc: now.AddDays(-10));
			return Task.FromResult(new SourceBatch<SourceEntity>(SourceAvailability.Available, [entity], null, "current_metadata_only"));
		}

		public Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken)
		{
			LastCollection = request;
			ObservationDto[] items = Views is null ? [] : IncludeComments
				? [Observation("views", Views.Value), Observation("likes", 0m), Observation("comments", 42m)]
				: [Observation("views", Views.Value), Observation("likes", 0m)];
			return Task.FromResult(new SourceBatch<ObservationDto>(SourceAvailability.Available, items, null,
				items.Length == 0 ? "metrics_unavailable" : "current_observations_only"));
		}

		private ObservationDto Observation(string metric, decimal value)
		{
			string id = ForeignObservation ? OtherVideoId : VideoId;
			return new ObservationDto("youtube", id, "video", metric, value, "count", now, now, now, now, null, null,
				"observed", JsonSerializer.Serialize(new { url = "https://www.googleapis.com/youtube/v3/videos", videoId = id, actualValue = value }), "fake-source-v1");
		}
	}
}
