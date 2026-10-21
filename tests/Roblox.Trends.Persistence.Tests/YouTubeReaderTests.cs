using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class YouTubeReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task AcceptedLinksPreserveAllEvidenceButSharedVideosAndObservationsAreNotDuplicated()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.AddRange(Game(1, now), Game(2, now));
		ExternalEntityRow accepted = Video("accepted", now);
		ExternalEntityRow rejected = Video("rejected", now);
		ExternalEntityRow suggested = Video("suggested", now);
		ExternalEntityRow tiktok = Video("tiktok", now);
		tiktok.SourceId = "tiktok";
		db.ExternalEntities.AddRange(accepted, rejected, suggested, tiktok);
		db.Classifications.AddRange(Link(accepted, 1, now), Link(accepted, 1, now), Link(accepted, 2, now),
			Link(rejected, 1, now, "rejected"), Link(suggested, 1, now, "suggested"), Link(tiktok, 1, now));
		ExternalObservationRow selected = Views(accepted, now, now);
		db.ExternalObservations.AddRange(selected, Views(rejected, now, now), Views(suggested, now, now), Views(tiktok, now, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default);

		Assert.Equal(2, input.ExternalContent!.Count);
		Assert.Equal(4, input.Classifications!.Count);
		Assert.Equal(selected.Provenance, Assert.Single(input.ExternalObservations!).Provenance);
		ExternalContentDto content = Assert.Single(input.ExternalContent, item => item.Id == accepted.Id);
		Assert.Equal(accepted.PublishedAtUtc, content.PublishedAtUtc);
		Assert.Equal(accepted.ChannelId, content.ChannelId);
		Assert.Equal(accepted.MetadataObservedAtUtc, content.MetadataObservedAtUtc);
		Assert.Equal(accepted.MetadataProvenance, content.MetadataProvenance);
	}

	[Theory]
	[InlineData("source")]
	[InlineData("region")]
	[InlineData("language")]
	public async Task UnrequestedSourceOrScopedRequestDoesNotLoadGlobalViews(string exclusion)
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		ExternalEntityRow video = Video("scoped", now);
		db.Games.Add(Game(1, now));
		db.ExternalEntities.Add(video);
		db.Classifications.Add(Link(video, 1, now));
		ExternalObservationRow observation = Views(video, now, now);
		observation.ExpiresAtUtc = now.AddSeconds(1);
		db.ExternalObservations.Add(observation);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		AnalysisJobRequestDto request = exclusion switch
		{
			"source" => Request() with { SourceIds = ["roblox"] },
			"region" => Request() with { Regions = ["US"] },
			_ => Request() with { Languages = ["en"] }
		};

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(request, default);

		Assert.Empty(input.ExternalObservations!);
		Assert.Single(input.ExternalContent!);
		Assert.Single(input.Classifications!);
		Assert.Equal(now.AddDays(1), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task FutureMetadataRetainsCorpusMembershipAndTimestampButCannotSupplyPublicationOrChannel()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		ExternalEntityRow futureMetadata = Video("future-metadata", now);
		futureMetadata.MetadataObservedAtUtc = now.AddMinutes(1);
		ExternalEntityRow expired = Video("expired", now);
		expired.ExpiresAtUtc = now;
		ExternalEntityRow futurePersisted = Video("future-persisted", now);
		futurePersisted.PersistedAtUtc = now.AddMinutes(1);
		ExternalEntityRow futureReviewed = Video("future-reviewed", now);
		ClassificationRow futureLink = Link(futureReviewed, 1, now);
		futureLink.ReviewedAtUtc = now.AddMinutes(1);
		db.Games.Add(Game(1, now));
		db.ExternalEntities.AddRange(futureMetadata, expired, futurePersisted, futureReviewed);
		db.Classifications.AddRange(Link(futureMetadata, 1, now), Link(expired, 1, now), Link(futurePersisted, 1, now), futureLink);
		db.ExternalObservations.Add(Views(futureMetadata, now, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default);

		ExternalContentDto content = Assert.Single(input.ExternalContent!);
		Assert.Equal(futureMetadata.Id, content.Id);
		Assert.Equal(futureMetadata.MetadataObservedAtUtc, content.MetadataObservedAtUtc);
		Assert.Null(content.PublishedAtUtc);
		Assert.Null(content.ChannelId);
		Assert.Null(content.MetadataProvenance);
		Assert.Single(input.ExternalObservations!);
		Assert.Single(input.Classifications!);
	}

	[Fact]
	public async Task ViewsHistoryIncludesSupportBoundaryAndIntermediatePointsButRejectsUnusableRows()
	{
		DateTime now = UtcNow();
		DateTime supportUtc = now - AnalysisTemporalPolicy.VisitsWindow - AnalysisTemporalPolicy.VisitsWindow
			- AnalysisTemporalPolicy.MaximumCurrentAge - AnalysisTemporalPolicy.BaselineTolerance;
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		ExternalEntityRow video = Video("history", now);
		db.Games.Add(Game(1, now));
		db.ExternalEntities.Add(video);
		db.Classifications.Add(Link(video, 1, now));
		ExternalObservationRow baseline = Views(video, supportUtc, now);
		baseline.ExpiresAtUtc = now.AddMinutes(20);
		ExternalObservationRow intermediate = Views(video, now.AddDays(-3), now);
		ExternalObservationRow current = Views(video, now, now);
		var excluded = new List<ExternalObservationRow>();
		void Exclude(Action<ExternalObservationRow> change)
		{
			ExternalObservationRow row = Views(video, now, now);
			change(row);
			excluded.Add(row);
		}
		Exclude(row => row.ExpiresAtUtc = now);
		Exclude(row => row.PersistedAtUtc = now.AddSeconds(1));
		Exclude(row => row.CollectedAtUtc = now.AddSeconds(1));
		Exclude(row => { row.ObservedAtUtc = now.AddSeconds(1); row.WindowStartUtc = row.ObservedAtUtc; row.WindowEndUtc = row.ObservedAtUtc; });
		Exclude(row => { row.ObservedAtUtc = supportUtc.AddTicks(-10); row.WindowStartUtc = row.ObservedAtUtc; row.WindowEndUtc = row.ObservedAtUtc; });
		Exclude(row => row.WindowStartUtc = now.AddSeconds(-1));
		Exclude(row => row.WindowEndUtc = now.AddSeconds(1));
		Exclude(row => row.SourceId = "tiktok");
		Exclude(row => row.ExternalEntityId = "mismatch");
		Exclude(row => row.EntityKind = "channel");
		Exclude(row => row.MetricKey = "likes");
		Exclude(row => row.UnitScale = "percent");
		Exclude(row => row.DataQuality = "estimated");
		Exclude(row => row.Region = "US");
		Exclude(row => row.Language = "en");
		db.ExternalObservations.AddRange(excluded.Append(baseline).Append(intermediate).Append(current));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default);

		Assert.Equal(now.AddDays(-7), input.PeriodStartUtc);
		Assert.Equal(new[] { baseline.Provenance, intermediate.Provenance, current.Provenance },
			input.ExternalObservations!.Select(row => row.Provenance));
		Assert.Equal(now.AddMinutes(20), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task CombinedGameAndExternalObservationCapacityFailsRatherThanTruncating()
	{
		DateTime now = UtcNow();
		DateTime expiry = now.AddDays(1);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		ExternalEntityRow video = Video("capacity", now);
		db.Games.Add(Game(1, now));
		db.ExternalEntities.Add(video);
		db.Classifications.Add(Link(video, 1, now));
		db.ExternalObservations.Add(Views(video, now, now));
		await db.SaveChangesAsync();
		const int BatchSize = 1000;
		int observationCount = PostgresAnalysisInputReader.MaximumObservations;
		int inserted = 0;
		for (int first = 1; first <= observationCount; first += BatchSize)
		{
			int last = Math.Min(first + BatchSize - 1, observationCount);
			inserted += await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO game_observations (id, semantic_key, payload_hash, universe_id, source_id, external_entity_id,
			    entity_kind, metric_key, value, unit_scale, window_start_utc, window_end_utc, observed_at_utc, collected_at_utc,
			    region, language, data_quality, provenance, adapter_version, persisted_at_utc, expires_at_utc)
			SELECT md5('youtube_capacity_' || entry)::uuid, md5('youtube_capacity_' || entry), md5('payload_' || entry),
			    1, 'roblox', '1', 'game', 'ccu', entry, 'concurrent_players', {now}, {now}, {now}, {now},
			    NULL, NULL, 'observed', 'capacity-test', 'test-v1', {now}, {expiry}
			FROM generate_series({first}, {last}) AS entry
			""");
		}
		Assert.Equal(observationCount, inserted);
		db.ChangeTracker.Clear();

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
			() => new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default));

		Assert.Equal("analysis_observation_capacity_exceeded", error.Message);
	}

	[Fact]
	public async Task SnapshotPersistsRawExternalInputsMetadataAndAcceptedReviewEvidenceWithSupportExpiry()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		ExternalEntityRow video = Video("persisted", now);
		video.PublishedAtUtc = now.AddDays(-10);
		ClassificationRow link = Link(video, 1, now);
		link.ReviewedBy = "reviewer";
		link.ReviewNote = "Checked gameplay.";
		ExternalObservationRow baseline = Views(video, now.AddDays(-7).AddMinutes(-10), now);
		baseline.ExpiresAtUtc = now.AddMinutes(30);
		db.Games.Add(Game(1, now));
		db.ExternalEntities.Add(video);
		db.Classifications.Add(link);
		db.ExternalObservations.AddRange(baseline, Views(video, now, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		Guid jobId = (await jobs.CreateAsync(Request(), default)).Value!.JobId;
		JobLease lease = (await queue.ClaimAsync(["analysis"], null, "youtube-input-test", TimeSpan.FromMinutes(5), default))!;

		Assert.True(await new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock).ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		AnalysisSnapshotRow row = await db.AnalysisSnapshots.SingleAsync();
		using JsonDocument inputs = JsonDocument.Parse(row.InputsJson);
		JsonElement input = inputs.RootElement.GetProperty("input");
		JsonElement content = Assert.Single(input.GetProperty("externalContent").EnumerateArray());
		Assert.Equal(video.ChannelId, content.GetProperty("channelId").GetString());
		Assert.Equal(video.MetadataProvenance, content.GetProperty("metadataProvenance").GetString());
		Assert.Equal(video.PublishedAtUtc, content.GetProperty("publishedAtUtc").GetDateTime());
		Assert.Equal(2, input.GetProperty("externalObservations").GetArrayLength());
		Assert.Contains(input.GetProperty("externalObservations").EnumerateArray(),
			item => item.GetProperty("provenance").GetString() == baseline.Provenance);
		Assert.Equal("reviewer", Assert.Single(input.GetProperty("classifications").EnumerateArray()).GetProperty("reviewedBy").GetString());
		Assert.Equal(now.AddMinutes(30), row.ExpiresAtUtc);
	}

	[Fact]
	public async Task PersistedSnapshotsKeepActivityAndPublicationBranchesIndependentForRealisticPublicationHistory()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.AddRange(Game(1, now), Game(2, now));
		foreach (long gameId in new long[] { 1, 2 })
		{
			ExternalEntityRow video = Video($"old-{gameId}", now);
			video.PublishedAtUtc = now.AddDays(-10);
			video.ChannelId = $"previous-channel-{gameId}";
			db.ExternalEntities.Add(video);
			db.Classifications.Add(Link(video, gameId, now));
			ExternalObservationRow baseline = Views(video, now.AddDays(-7), now);
			baseline.Value = 100m;
			baseline.ExpiresAtUtc = now.AddMinutes(30);
			ExternalObservationRow current = Views(video, now, now);
			current.Value = 100m + gameId * 700m;
			db.ExternalObservations.AddRange(baseline, current);
		}
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		var handler = new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock);

		async Task<AnalysisSnapshotDto> RunSnapshotAsync()
		{
			Guid jobId = (await jobs.CreateAsync(Request(), default)).Value!.JobId;
			JobLease lease = (await queue.ClaimAsync(["analysis"], null, "youtube-pipeline-test", TimeSpan.FromMinutes(5), default))!;
			Assert.True(await handler.ExecuteAsync(lease, default));
			db.ChangeTracker.Clear();
			Assert.Equal("completed", (await jobs.GetStatusAsync(jobId, default)).Value!.Status);
			return (await jobs.GetSnapshotAsync(jobId, default)).Value!;
		}

		AnalysisSnapshotDto oldCorpus = await RunSnapshotAsync();
		foreach (GameScoreExplanationDto explanation in oldCorpus.Explanation!.Games)
		{
			long id = explanation.UniverseId;
			YouTubeIndicatorsDto youtube = explanation.YouTubeIndicators!;
			Assert.Equal(id * 100m, youtube.ActivityViewsPerDay);
			Assert.Equal(id - 1m, explanation.NormalizedComponents["youtube_activity"]);
			Assert.Equal(0, youtube.NewContentCount7d);
			Assert.Equal(0, youtube.DistinctChannels7d);
			Assert.Null(explanation.NormalizedComponents["new_content_count"]);
			YouTubeVideoEvidenceDto evidence = Assert.Single(youtube.Videos);
			Assert.Equal(now.AddDays(-7), evidence.BaselineViews!.ObservedAtUtc);
			Assert.Equal(7m * 86400m, evidence.ElapsedSeconds);
			Assert.Single(evidence.LinkIds);
		}

		// New publications cannot possess a seven-day history yet; their views remain missing, not invented.
		foreach (long gameId in new long[] { 1, 2 })
		{
			for (int index = 0; index < gameId; index++)
			{
				ExternalEntityRow video = Video($"new-{gameId}-{index}", now);
				video.ChannelId = $"new-channel-{gameId}-{index}";
				db.ExternalEntities.Add(video);
				db.Classifications.Add(Link(video, gameId, now));
			}
		}
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		AnalysisSnapshotDto newCorpus = await RunSnapshotAsync();
		foreach (GameScoreExplanationDto explanation in newCorpus.Explanation!.Games)
		{
			long id = explanation.UniverseId;
			YouTubeIndicatorsDto youtube = explanation.YouTubeIndicators!;
			Assert.Null(youtube.ActivityViewsPerDay);
			Assert.Null(explanation.NormalizedComponents["youtube_activity"]);
			Assert.Equal((int)id, youtube.NewContentCount7d);
			Assert.Equal((int)id, youtube.DistinctChannels7d);
			Assert.Equal(1, youtube.PreviousDistinctChannels7d);
			Assert.Equal((int)id - 1, youtube.CreatorBreadthGrowth7d);
			foreach (string component in new[] { "new_content_count", "influencer_breadth", "creator_breadth_growth" })
			{
				Assert.Equal(id - 1m, explanation.NormalizedComponents[component]);
			}
			Assert.Contains("search_interest", explanation.MissingComponents["popularity"]);
			Assert.Contains("acceleration", explanation.MissingComponents["growth"]);
		}
		Assert.All(oldCorpus.Games.Concat(newCorpus.Games), game =>
		{
			Assert.Null(game.PopularityScore);
			Assert.Null(game.GrowthScore);
			Assert.Null(game.OpportunityScore);
		});
		AnalysisSnapshotRow[] saved = await db.AnalysisSnapshots.OrderBy(row => row.SnapshotId).ToArrayAsync();
		Assert.Equal(2, saved.Length);
		Assert.All(saved, row => Assert.Equal(now.AddMinutes(30), row.ExpiresAtUtc));
		AnalysisSnapshotRow second = Assert.Single(saved, row => row.SnapshotId == newCorpus.SnapshotId);
		using JsonDocument inputs = JsonDocument.Parse(second.InputsJson);
		Assert.Equal("tracked_accepted_linked_youtube_videos", inputs.RootElement.GetProperty("parameters")
			.GetProperty("youtube").GetProperty("scope").GetString());
		Assert.Equal(5, inputs.RootElement.GetProperty("input").GetProperty("externalContent").GetArrayLength());
		Assert.Equal(4, inputs.RootElement.GetProperty("input").GetProperty("externalObservations").GetArrayLength());
		Assert.Equal(5, inputs.RootElement.GetProperty("input").GetProperty("classifications").GetArrayLength());
		Assert.Equal(newCorpus.Explanation!.Games[1].YouTubeIndicators!.Videos.Count,
			inputs.RootElement.GetProperty("explanation").GetProperty("games")[1].GetProperty("youTubeIndicators").GetProperty("videos").GetArrayLength());
		AnalysisSnapshotDto unchanged = (await jobs.GetSnapshotAsync(oldCorpus.SnapshotId, default)).Value!;
		Assert.All(unchanged.Explanation!.Games, game => Assert.NotNull(game.YouTubeIndicators!.ActivityViewsPerDay));
	}

	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static AnalysisJobRequestDto Request() => new("7d", ["roblox", "youtube"], [], [], new AnalysisFilterDto([], null, null), "normal");

	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = "Creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};

	private static ExternalEntityRow Video(string id, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SourceId = "youtube", ExternalEntityId = id, EntityKind = "video", Title = "Game gameplay",
		Url = $"https://example.test/watch/{id}", PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2),
		PublishedAtUtc = now.AddDays(-2), ChannelId = "channel-id", MetadataObservedAtUtc = now.AddMinutes(-1),
		MetadataProvenance = "youtube:videos.list:snippet"
	};

	private static ClassificationRow Link(ExternalEntityRow video, long universeId, DateTime now, string status = "accepted") => new()
	{
		Id = Guid.NewGuid(), TargetKind = "external_entity", TargetId = video.Id.ToString("D"), LabelType = "game_link",
		LabelValue = universeId.ToString(System.Globalization.CultureInfo.InvariantCulture), Confidence = "manual", Source = "researcher", Status = status,
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(1), ReviewedAtUtc = now.AddMinutes(-1)
	};

	private static ExternalObservationRow Views(ExternalEntityRow video, DateTime observedAtUtc, DateTime now) => new()
	{
		Id = Guid.NewGuid(), EntityId = video.Id, SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		SourceId = video.SourceId, ExternalEntityId = video.ExternalEntityId, EntityKind = "video", MetricKey = "views", Value = 100m,
		UnitScale = "count", WindowStartUtc = observedAtUtc, WindowEndUtc = observedAtUtc, ObservedAtUtc = observedAtUtc,
		CollectedAtUtc = observedAtUtc, DataQuality = "observed", Provenance = $"youtube:videos.list:{Guid.NewGuid():N}",
		AdapterVersion = "test-v1", PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private sealed class FixedTimeProvider(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}
