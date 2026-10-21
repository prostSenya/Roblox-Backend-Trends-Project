using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class VisitsAccelerationReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Theory]
	[InlineData("7d", 7)]
	[InlineData("14d", 14)]
	public async Task ThirdSupportBoundaryIsInclusiveWithoutChangingPublicPeriod(string preset, int days)
	{
		DateTime now = UtcNow();
		DateTime support = now.AddDays(-14).AddMinutes(-30);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		GameObservationRow boundary = Visits(1, 100m, support, now);
		boundary.ExpiresAtUtc = now.AddMinutes(25);
		GameObservationRow outside = Visits(1, 50m, support.AddTicks(-10), now);
		outside.ExpiresAtUtc = now.AddMinutes(1);
		db.GameObservations.AddRange(boundary, outside, Visits(1, 200m, now.AddDays(-10), now), Visits(1, 300m, now, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(preset), default);

		Assert.Equal(now.AddDays(-days), input.PeriodStartUtc);
		Assert.Equal(3, input.Observations.Count);
		Assert.Equal(boundary.Provenance, input.Observations[0].Provenance);
		Assert.DoesNotContain(input.Observations, row => row.Provenance == outside.Provenance);
		Assert.Equal(now.AddMinutes(25), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task ProductHistoryIncludesBoundedFourteenDayYouTubeSupport()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ExternalEntityRow video = Video(now);
		db.ExternalEntities.Add(video);
		db.Classifications.Add(Link(video, now));
		GameObservationRow third = Visits(1, 100m, now.AddDays(-14).AddMinutes(-30), now);
		db.GameObservations.Add(third);
		ExternalObservationRow boundary = Views(video, now.AddDays(-14).AddMinutes(-30), now);
		ExternalObservationRow old = Views(video, now.AddDays(-14), now);
		old.ExpiresAtUtc = now.AddSeconds(1);
		ExternalObservationRow outside = Views(video, boundary.ObservedAtUtc.AddTicks(-10), now);
		db.ExternalObservations.AddRange(boundary, outside, old);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request() with { SourceIds = ["roblox", "youtube"] }, default);

		Assert.Equal(third.Provenance, Assert.Single(input.Observations).Provenance);
		Assert.Equal(new[] { boundary.Provenance, old.Provenance }, input.ExternalObservations!.Select(row => row.Provenance));
		Assert.DoesNotContain(input.ExternalObservations!, row => row.Provenance == outside.Provenance);
		Assert.Equal(now.AddSeconds(1), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task SupportHistoryCountsTowardCombinedCapacityWithExternalViews()
	{
		DateTime now = UtcNow();
		DateTime support = now.AddDays(-14);
		DateTime expiry = now.AddDays(1);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ExternalEntityRow video = Video(now);
		db.ExternalEntities.Add(video);
		db.Classifications.Add(Link(video, now));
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
			SELECT md5('acceleration_capacity_' || entry)::uuid, md5('acceleration_capacity_' || entry), md5('payload_' || entry),
			    1, 'roblox', '1', 'game', 'visits', entry, 'count', {support}, {support}, {support}, {support},
			    NULL, NULL, 'observed', 'capacity-test', 'test-v1', {now}, {expiry}
			FROM generate_series({first}, {last}) AS entry
			""");
		}
		Assert.Equal(observationCount, inserted);
		db.ChangeTracker.Clear();

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			new PostgresAnalysisInputReader(db, clock).ReadAsync(Request() with { SourceIds = ["roblox", "youtube"] }, default));

		Assert.Equal("analysis_observation_capacity_exceeded", error.Message);
	}

	[Fact]
	public async Task SnapshotPersistsBothActualVelocitiesSignedChangeNormalizationAndSupportProvenance()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.AddRange(Game(1, now), Game(2, now));
		var thirds = new List<GameObservationRow>();
		foreach (long id in new long[] { 1, 2 })
		{
			GameObservationRow third = Visits(id, 100m, now.AddDays(-14), now);
			third.ExpiresAtUtc = now.AddMinutes(30);
			thirds.Add(third);
			GameObservationRow intermediate = Visits(id, 400m, now.AddDays(-10), now);
			intermediate.ExpiresAtUtc = now.AddMinutes(20);
			db.GameObservations.AddRange(third, intermediate, Visits(id, 800m, now.AddDays(-7), now),
				Visits(id, id == 1 ? 1150m : 2200m, now, now));
		}
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		AnalysisSnapshotDto snapshot = await RunAsync(db, clock);

		Assert.Equal(now.AddDays(-7), snapshot.PeriodStartUtc);
		foreach (GameScoreExplanationDto explanation in snapshot.Explanation!.Games)
		{
			long id = explanation.UniverseId;
			GameTemporalEvidenceDto temporal = explanation.TemporalEvidence!;
			VisitsAccelerationEvidenceDto acceleration = temporal.Acceleration!;
			Assert.Equal(id == 1 ? 50m : 200m, temporal.VisitsVelocityPerDay);
			Assert.Equal(100m, acceleration.PreviousVelocityPerDay);
			Assert.Equal(id == 1 ? -50m : 100m, acceleration.VelocityChangePerDay);
			Assert.Equal(id - 1m, explanation.NormalizedComponents["acceleration"]);
			Assert.Equal(7m * 86400m, acceleration.PreviousElapsedSeconds);
			Assert.Equal(thirds[(int)id - 1].Provenance, acceleration.PreviousBaseline!.Provenance);
		}
		AnalysisSnapshotRow saved = await db.AnalysisSnapshots.SingleAsync();
		Assert.Equal(now.AddMinutes(20), saved.ExpiresAtUtc);
		using JsonDocument json = JsonDocument.Parse(saved.InputsJson);
		Assert.Equal("v7-product-pilot", json.RootElement.GetProperty("algorithmVersion").GetString());
		Assert.Equal(now.AddDays(-14).AddMinutes(-30), json.RootElement.GetProperty("parameters").GetProperty("observationStartUtc").GetDateTime());
		Assert.Equal(8, json.RootElement.GetProperty("input").GetProperty("observations").GetArrayLength());
		Assert.Contains(json.RootElement.GetProperty("input").GetProperty("observations").EnumerateArray(),
			row => row.GetProperty("provenance").GetString() == thirds[0].Provenance);
		Assert.Equal(-50m, json.RootElement.GetProperty("explanation").GetProperty("games")[0]
			.GetProperty("temporalEvidence").GetProperty("acceleration").GetProperty("velocityChangePerDay").GetDecimal());
	}

	[Fact]
	public async Task PriorWeekResetPreservesValidRecentWeekDeltaAndVelocity()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		GameObservationRow reset = Visits(1, 50m, now.AddDays(-10), now);
		reset.ExpiresAtUtc = now.AddMinutes(15);
		db.GameObservations.AddRange(Visits(1, 100m, now.AddDays(-14), now), reset,
			Visits(1, 800m, now.AddDays(-7), now), Visits(1, 1500m, now, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisSnapshotDto snapshot = await RunAsync(db, clock);

		Assert.Equal(700m, Assert.Single(snapshot.Games).VisitsDelta7d);
		GameScoreExplanationDto explanation = Assert.Single(snapshot.Explanation!.Games);
		Assert.Equal(100m, explanation.TemporalEvidence!.VisitsVelocityPerDay);
		Assert.Null(explanation.TemporalEvidence.Acceleration!.PreviousVelocityPerDay);
		Assert.Null(explanation.TemporalEvidence.Acceleration.VelocityChangePerDay);
		Assert.Null(explanation.NormalizedComponents["acceleration"]);
		Assert.NotEmpty(explanation.TemporalEvidence.Acceleration.Limitations);
		Assert.Equal(now.AddMinutes(15), (await db.AnalysisSnapshots.SingleAsync()).ExpiresAtUtc);
	}

	private static async Task<AnalysisSnapshotDto> RunAsync(TrendsDbContext db, TimeProvider clock)
	{
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		Guid jobId = (await jobs.CreateAsync(Request(), default)).Value!.JobId;
		JobLease lease = (await queue.ClaimAsync(["analysis"], null, "visits-acceleration-test", TimeSpan.FromMinutes(5), default))!;
		Assert.True(await new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock).ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		return (await jobs.GetSnapshotAsync(jobId, default)).Value!;
	}

	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static AnalysisJobRequestDto Request(string preset = "7d") => new(preset, ["roblox"], [], [], new AnalysisFilterDto([], null, null), "normal");
	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = "Creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};
	private static GameObservationRow Visits(long id, decimal value, DateTime observed, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"), UniverseId = id,
		SourceId = "roblox", ExternalEntityId = id.ToString(CultureInfo.InvariantCulture), EntityKind = "game", MetricKey = "visits",
		Value = value, UnitScale = "count", WindowStartUtc = observed, WindowEndUtc = observed, ObservedAtUtc = observed,
		CollectedAtUtc = observed, DataQuality = "observed", Provenance = $"visits:{Guid.NewGuid():N}", AdapterVersion = "test-v1",
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};
	private static ExternalEntityRow Video(DateTime now) => new()
	{
		Id = Guid.NewGuid(), SourceId = "youtube", ExternalEntityId = "test-video", EntityKind = "video", Title = "Game 1",
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};
	private static ClassificationRow Link(ExternalEntityRow video, DateTime now) => new()
	{
		Id = Guid.NewGuid(), TargetKind = "external_entity", TargetId = video.Id.ToString("D"), LabelType = "game_link", LabelValue = "1",
		Confidence = "manual", Source = "researcher", Status = "accepted", ReviewedAtUtc = now.AddMinutes(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(1)
	};
	private static ExternalObservationRow Views(ExternalEntityRow video, DateTime observed, DateTime now) => new()
	{
		Id = Guid.NewGuid(), EntityId = video.Id, SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		SourceId = "youtube", ExternalEntityId = video.ExternalEntityId, EntityKind = "video", MetricKey = "views", Value = 100m,
		UnitScale = "count", WindowStartUtc = observed, WindowEndUtc = observed, ObservedAtUtc = observed, CollectedAtUtc = observed,
		DataQuality = "observed", Provenance = $"views:{Guid.NewGuid():N}", AdapterVersion = "test-v1",
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};
	private sealed class FixedTimeProvider(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}
