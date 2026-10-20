using System.Globalization;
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

public sealed class AnalysisReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ReaderAppliesClassificationPeriodSourceRegionLanguageAndRetentionFilters()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		GameRow expiredGame = Game(3, now);
		expiredGame.ExpiresAtUtc = now.AddDays(-1);
		expiredGame.PersistedAtUtc = now.AddDays(-46);
		db.Games.AddRange(Game(1, now), Game(2, now), expiredGame);
		db.Classifications.AddRange(Label(1, "mechanic", "simulator", now), Label(1, "theme", "city", now),
			Label(2, "mechanic", "simulator", now), Label(2, "theme", "forest", now),
			Label(3, "mechanic", "simulator", now), Label(3, "theme", "city", now));
		GameObservationRow selected = Observation(1, now);
		selected.ExpiresAtUtc = now.AddDays(1);
		GameObservationRow wrongRegion = Observation(1, now);
		wrongRegion.Region = "GB";
		GameObservationRow wrongLanguage = Observation(1, now);
		wrongLanguage.Language = "fr";
		GameObservationRow wrongSource = Observation(1, now);
		wrongSource.SourceId = "youtube";
		GameObservationRow oldWindow = Observation(1, now.AddDays(-15));
		oldWindow.PersistedAtUtc = now.AddDays(-1);
		oldWindow.ExpiresAtUtc = now.AddDays(1);
		GameObservationRow expired = Observation(1, now);
		expired.PersistedAtUtc = now.AddDays(-46);
		expired.ExpiresAtUtc = now.AddDays(-1);
		db.GameObservations.AddRange(selected, wrongRegion, wrongLanguage, wrongSource, oldWindow, expired, Observation(2, now), Observation(3, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var request = new AnalysisJobRequestDto("14d", ["roblox"], ["US"], ["en"], new AnalysisFilterDto([], "simulator", "city"), "normal");

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(request, default);

		Assert.Equal(1L, Assert.Single(input.Games).UniverseId);
		Assert.Equal("simulator", input.Games[0].MainMechanic);
		Assert.Equal("city", input.Games[0].Theme);
		Assert.Equal(selected.Provenance, Assert.Single(input.Observations).Provenance);
		Assert.Equal(now, input.CapturedAtUtc);
		Assert.Equal(now.AddDays(-14), input.PeriodStartUtc);
		Assert.Equal(now.AddDays(1), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task ReaderRejectsAnOversizedGameSelectionWithoutSilentlyTruncating()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.AddRange(Enumerable.Range(1, PostgresAnalysisInputReader.MaximumGames + 1).Select(id => Game(id, now)));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
			() => new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default));

		Assert.Equal("analysis_game_capacity_exceeded", error.Message);
	}

	[Fact]
	public async Task ReaderRejectsAnOversizedObservationSelectionWithoutSilentlyTruncating()
	{
		DateTime now = GetUtcNow();
		DateTime expiry = now.AddDays(1);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		const int BatchSize = 1000;
		int observationCount = PostgresAnalysisInputReader.MaximumObservations + 1;
		int inserted = 0;
		for (int first = 1; first <= observationCount; first += BatchSize)
		{
			int last = Math.Min(first + BatchSize - 1, observationCount);
			inserted += await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO game_observations (id, semantic_key, payload_hash, universe_id, source_id, external_entity_id,
			    entity_kind, metric_key, value, unit_scale, window_start_utc, window_end_utc, observed_at_utc, collected_at_utc,
			    region, language, data_quality, provenance, adapter_version, persisted_at_utc, expires_at_utc)
			SELECT md5('analysis_obs_' || entry)::uuid, md5('analysis_obs_' || entry), md5('payload_' || entry),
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
	public async Task SevenDayJobUsesSupportBaselineAndPersistsItsEvidenceAndExpiry()
	{
		DateTime now = GetUtcNow();
		DateTime currentUtc = now.AddMinutes(-10);
		DateTime baselineUtc = currentUtc.AddDays(-7).AddMinutes(2);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		GameObservationRow baseline = VisitsObservation(1000m, baselineUtc, now);
		baseline.ExpiresAtUtc = now.AddMinutes(30);
		GameObservationRow intermediate = VisitsObservation(1200m, now.AddDays(-3), now);
		GameObservationRow current = VisitsObservation(1400m, currentUtc, now);
		db.GameObservations.AddRange(baseline, intermediate, current);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		AnalysisJobRequestDto request = Request() with { PeriodPreset = "7d" };
		var accepted = await jobs.CreateAsync(request, default);
		Guid jobId = accepted.Value!.JobId;
		JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null, "support-history-test", TimeSpan.FromMinutes(5), default));
		var handler = new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock);

		Assert.True(await handler.ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		AnalysisSnapshotDto snapshot = Assert.IsType<AnalysisSnapshotDto>(await snapshots.ReadAsync(jobId, default));
		AnalysisSnapshotRow row = await db.AnalysisSnapshots.SingleAsync(item => item.SnapshotId == jobId);
		GameTemporalEvidenceDto evidence = Assert.IsType<GameTemporalEvidenceDto>(Assert.Single(snapshot.Explanation!.Games).TemporalEvidence);

		Assert.Equal(now.AddDays(-7), snapshot.PeriodStartUtc);
		Assert.Equal(400m, Assert.Single(snapshot.Games).VisitsDelta7d);
		Assert.Equal(currentUtc, evidence.VisitsCurrent!.ObservedAtUtc);
		Assert.Equal(baselineUtc, evidence.VisitsBaseline!.ObservedAtUtc);
		Assert.Equal(baseline.Provenance, evidence.VisitsBaseline.Provenance);
		Assert.Equal((decimal)(currentUtc - baselineUtc).Ticks / TimeSpan.TicksPerSecond, evidence.VisitsElapsedSeconds);
		Assert.True(evidence.IsApproximateVisitsWindow);
		Assert.Equal(now.AddMinutes(30), row.ExpiresAtUtc);
		using JsonDocument inputs = JsonDocument.Parse(row.InputsJson);
		Assert.Equal("v6-external-interest", inputs.RootElement.GetProperty("algorithmVersion").GetString());
		Assert.Equal(3, inputs.RootElement.GetProperty("input").GetProperty("observations").GetArrayLength());
	}

	[Fact]
	public async Task SupportHistoryKeepsItsBoundaryButExcludesExpiredFutureWrongScopeAndOtherMetrics()
	{
		DateTime now = GetUtcNow();
		DateTime periodStartUtc = now.AddDays(-7);
		DateTime supportStartUtc = AnalysisTemporalPolicy.GetObservationStartUtc(periodStartUtc, now);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		GameObservationRow baseline = VisitsObservation(1000m, supportStartUtc, now);
		baseline.ExpiresAtUtc = now.AddMinutes(30);
		GameObservationRow intermediate = VisitsObservation(1200m, now.AddDays(-3), now);
		GameObservationRow current = VisitsObservation(1400m, now.AddMinutes(-10), now);
		GameObservationRow expired = VisitsObservation(1m, supportStartUtc.AddMinutes(1), now);
		expired.PersistedAtUtc = now.AddDays(-45);
		expired.ExpiresAtUtc = now;
		GameObservationRow futurePersisted = VisitsObservation(2m, supportStartUtc.AddMinutes(2), now);
		futurePersisted.PersistedAtUtc = now.AddMinutes(1);
		GameObservationRow futureCollected = VisitsObservation(3m, supportStartUtc.AddMinutes(3), now);
		futureCollected.CollectedAtUtc = now.AddMinutes(1);
		GameObservationRow futureObserved = VisitsObservation(4m, now.AddSeconds(1), now);
		GameObservationRow oldWindow = VisitsObservation(5m, supportStartUtc, now);
		oldWindow.WindowStartUtc = supportStartUtc.AddTicks(-10);
		GameObservationRow oldCcu = Observation(1, now);
		oldCcu.ObservedAtUtc = supportStartUtc;
		oldCcu.WindowStartUtc = supportStartUtc;
		oldCcu.WindowEndUtc = supportStartUtc;
		GameObservationRow oldFavorites = VisitsObservation(6m, supportStartUtc, now);
		oldFavorites.MetricKey = "favorites";
		GameObservationRow wrongSource = VisitsObservation(7m, supportStartUtc, now);
		wrongSource.SourceId = "youtube";
		GameObservationRow wrongRegion = VisitsObservation(8m, supportStartUtc, now);
		wrongRegion.Region = "GB";
		GameObservationRow wrongLanguage = VisitsObservation(9m, supportStartUtc, now);
		wrongLanguage.Language = "fr";
		GameObservationRow wrongUnit = VisitsObservation(10m, supportStartUtc, now);
		wrongUnit.UnitScale = "percent";
		GameObservationRow outside = VisitsObservation(11m, supportStartUtc.AddTicks(-10), now);
		db.GameObservations.AddRange(baseline, intermediate, current, expired, futurePersisted, futureCollected,
			futureObserved, oldWindow, oldCcu, oldFavorites, wrongSource, wrongRegion, wrongLanguage, wrongUnit, outside);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		AnalysisJobRequestDto request = Request() with { PeriodPreset = "7d", Regions = ["US"], Languages = ["en"] };

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(request, default);

		Assert.Equal(periodStartUtc, input.PeriodStartUtc);
		Assert.Equal(3, input.Observations.Count);
		Assert.Equal(new[] { baseline.Provenance, intermediate.Provenance, current.Provenance }, input.Observations.Select(observation => observation.Provenance));
		Assert.Equal(now.AddMinutes(30), input.EarliestExpiryUtc);
	}

	[Theory]
	[InlineData("30d", 30)]
	public async Task LongerPeriodsDoNotExpandTheirOriginalHistoryBoundary(string preset, int days)
	{
		DateTime now = GetUtcNow();
		DateTime startUtc = now.AddDays(-days);
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		GameObservationRow boundary = VisitsObservation(1000m, startUtc, now);
		GameObservationRow outside = VisitsObservation(900m, startUtc.AddTicks(-10), now);
		outside.ExpiresAtUtc = now.AddMinutes(1);
		GameObservationRow current = VisitsObservation(2000m, now, now);
		db.GameObservations.AddRange(boundary, outside, current);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request() with { PeriodPreset = preset }, default);

		Assert.Equal(startUtc, input.PeriodStartUtc);
		Assert.Equal(new[] { boundary.Provenance, current.Provenance }, input.Observations.Select(observation => observation.Provenance));
		Assert.Equal(now.AddDays(2), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task AnalysisJobPersistsSnapshotExplanationInputsAndEarliestExpiryAtomically()
	{
		DateTime now = GetUtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.AddRange(Game(1, now), Game(2, now));
		GameObservationRow first = Observation(1, now);
		first.ExpiresAtUtc = now.AddHours(1);
		db.GameObservations.AddRange(first, Observation(2, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		var accepted = await jobs.CreateAsync(Request(), default);
		Guid jobId = accepted.Value!.JobId;
		JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null, "analysis-test", TimeSpan.FromMinutes(5), default));
		var handler = new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock);

		Assert.True(await handler.ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		AnalysisSnapshotDto snapshot = Assert.IsType<AnalysisSnapshotDto>(await snapshots.ReadAsync(jobId, default));
		var status = await jobs.GetStatusAsync(jobId, default);
		AnalysisSnapshotRow row = await db.AnalysisSnapshots.SingleAsync(item => item.SnapshotId == jobId);

		Assert.Equal(jobId, snapshot.SnapshotId);
		Assert.Equal("completed", status.Value!.Status);
		Assert.Equal(jobId, status.Value.SnapshotId);
		Assert.Equal(2, snapshot.Games.Count);
		Assert.NotNull(snapshot.Explanation);
		Assert.Equal(now.AddHours(1), row.ExpiresAtUtc);
		using JsonDocument inputs = JsonDocument.Parse(row.InputsJson);
		Assert.Equal("v6-external-interest", inputs.RootElement.GetProperty("algorithmVersion").GetString());
		Assert.Equal(2, inputs.RootElement.GetProperty("input").GetProperty("observations").GetArrayLength());
		Assert.Equal(2, await db.SnapshotRows.CountAsync(item => item.SnapshotId == jobId));
		Assert.False(await handler.ExecuteAsync(lease, default));
		Assert.Single(await db.AnalysisSnapshots.ToListAsync());
	}

	private static AnalysisJobRequestDto Request() => new("14d", ["roblox"], [], [], new AnalysisFilterDto([], null, null), "normal");

	private static DateTime GetUtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);

	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = "Creator", FirstSeenAtUtc = now,
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};

	private static ClassificationRow Label(long id, string type, string value, DateTime now) => new()
	{
		Id = Guid.NewGuid(), TargetKind = "game", TargetId = id.ToString(CultureInfo.InvariantCulture), LabelType = type,
		LabelValue = value, Confidence = "manual", Source = "researcher", PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private static GameObservationRow Observation(long id, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		UniverseId = id, SourceId = "roblox", ExternalEntityId = id.ToString(CultureInfo.InvariantCulture), EntityKind = "game",
		MetricKey = "ccu", Value = id * 100m, UnitScale = "concurrent_players", WindowStartUtc = now,
		WindowEndUtc = now, ObservedAtUtc = now, CollectedAtUtc = now, Region = "US", Language = "en",
		DataQuality = "observed", Provenance = $"provenance-{Guid.NewGuid():N}", AdapterVersion = "test-v1",
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private static GameObservationRow VisitsObservation(decimal value, DateTime observedAtUtc, DateTime now)
	{
		GameObservationRow observation = Observation(1, now);
		observation.MetricKey = "visits";
		observation.UnitScale = "count";
		observation.Value = value;
		observation.WindowStartUtc = observedAtUtc;
		observation.WindowEndUtc = observedAtUtc;
		observation.ObservedAtUtc = observedAtUtc;
		observation.CollectedAtUtc = observedAtUtc;
		return observation;
	}

	private sealed class FixedTimeProvider(DateTime utc) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(utc);
	}
}
