using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Adapters.GoogleTrends;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class GoogleTrendsAnalysisReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ExplicitBatchPreservesWholeContextAndParentsIndependentlyOfGameFilter()
	{
		await using var db = fixture.CreateContext();
		DateTime now = UtcNow();
		GameRow first = Game(1, now);
		GameRow second = Game(2, now);
		second.ExpiresAtUtc = now.AddHours(2);
		db.Games.AddRange(first, second);
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, now, 1, 2);
		DateTime capture = UtcNow().AddMinutes(1);
		var reader = new PostgresAnalysisInputReader(db, new FixedClock(capture));
		AnalysisJobRequestDto request = Request(imported.Id) with { Filters = new([1], null, null) };

		AnalysisInput input = await reader.ReadAsync(request, default);

		Assert.Equal(1L, Assert.Single(input.Games).UniverseId);
		Assert.Equal(2, input.GoogleTrendsImport!.Series.Count);
		Assert.Equal(imported.ContextHash, input.GoogleTrendsImport.ContextHash);
		Assert.Equal(second.PersistedAtUtc, input.GamePersistedAtUtc![2]);
		Assert.Equal(first.PersistedAtUtc, input.GamePersistedAtUtc[1]);
		Assert.Equal(second.ExpiresAtUtc, input.EarliestExpiryUtc);
		Assert.Equal(capture.AddDays(-7), input.PeriodStartUtc);
		Assert.Null((await reader.ReadAsync(Request(null), default)).GoogleTrendsImport);
	}

	[Theory]
	[InlineData("7d")]
	[InlineData("14d")]
	[InlineData("30d")]
	public async Task FixedDailySearchWindowsRemainIndependentOfRequestedPeriod(string period)
	{
		await using var db = fixture.CreateContext();
		DateTime now = UtcNow();
		db.Games.AddRange(Game(1, now), Game(2, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, now, 1, 2);
		DateTime capture = UtcNow().AddMinutes(1);

		AnalysisInput input = await new PostgresAnalysisInputReader(db, new FixedClock(capture))
			.ReadAsync(Request(imported.Id) with { PeriodPreset = period }, default);
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		foreach (GameScoreExplanationDto game in snapshot.Explanation!.Games)
		{
			Assert.Equal(imported.Context.RangeEndUtc, game.SearchIndicators!.WindowEndUtc);
			Assert.Equal(imported.Context.RangeEndUtc.AddDays(-7), game.SearchIndicators.CurrentWindowStartUtc);
			Assert.Equal(imported.Context.RangeEndUtc.AddDays(-14), game.SearchIndicators.PreviousWindowStartUtc);
			Assert.Equal(game.UniverseId * 20m, game.SearchIndicators.InterestMean7d);
			Assert.Equal(game.UniverseId * 10m, game.SearchIndicators.Delta);
		}
	}

	[Theory]
	[InlineData("missing")]
	[InlineData("expired")]
	[InlineData("future")]
	public async Task ExplicitMissingExpiredOrFutureBatchFailsWithoutSelectingAnother(string reason)
	{
		await using var db = fixture.CreateContext();
		DateTime now = UtcNow();
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, now, 1);
		Guid selected = Guid.NewGuid();
		DateTime capture = UtcNow().AddMinutes(1);
		if (reason != "missing")
		{
			SearchImportRow row = Copy(await db.SearchImports.AsNoTracking().SingleAsync(), selected);
			row.PersistedAtUtc = reason == "future" ? capture.AddMinutes(1) : capture.AddDays(-45);
			row.ExpiresAtUtc = reason == "expired" ? capture : capture.AddDays(1);
			db.SearchImports.Add(row);
			await db.SaveChangesAsync();
		}

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new PostgresAnalysisInputReader(db, new FixedClock(capture)).ReadAsync(Request(selected), default));

		Assert.Equal("analysis_search_import_missing_or_expired", error.Code);
		Assert.False(error.Retryable);
		Assert.NotNull((await new PostgresAnalysisInputReader(db, new FixedClock(capture)).ReadAsync(Request(imported.Id), default)).GoogleTrendsImport);
	}

	[Theory]
	[InlineData("id")]
	[InlineData("hash")]
	[InlineData("source")]
	[InlineData("future_export")]
	[InlineData("count")]
	[InlineData("oversized")]
	public async Task InvalidStoredBatchCannotEnterAnalysis(string reason)
	{
		await using var db = fixture.CreateContext();
		DateTime now = UtcNow();
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, now, 1);
		DateTime capture = UtcNow().AddMinutes(1);
		Guid id = Guid.NewGuid();
		SearchImportRow row = Copy(await db.SearchImports.AsNoTracking().SingleAsync(), id);
		GoogleTrendsImportDto content = imported with { Id = id };
		content = reason switch
		{
			"id" => content with { Id = Guid.NewGuid() },
			"hash" => content with { ContextHash = new string('0', 64) },
			"source" => content with { SourceId = "wordstat" },
			"future_export" => content with { ExportedAtUtc = capture.AddMinutes(1) },
			"oversized" => content with { SourceUrl = new string('x', 1048577) },
			_ => content
		};
		row.ContentJson = JsonSerializer.Serialize(content, s_json);
		if (reason == "count") { row.PointCount = 31; }
		db.SearchImports.Add(row);
		await db.SaveChangesAsync();

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new PostgresAnalysisInputReader(db, new FixedClock(capture)).ReadAsync(Request(id), default));

		Assert.Equal("analysis_search_import_invalid", error.Code);
		Assert.False(error.Retryable);
	}

	[Fact]
	public async Task ChangedAndMissingParentsRemainDiagnosticInputsInsteadOfBeingRebound()
	{
		await using var db = fixture.CreateContext();
		DateTime now = UtcNow();
		db.Games.AddRange(Game(1, now), Game(2, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, now, 1, 2);
		await db.Database.ExecuteSqlRawAsync("DELETE FROM games");
		GameRow replacement = Game(1, now);
		replacement.PersistedAtUtc = now.AddSeconds(1);
		db.ChangeTracker.Clear();
		db.Games.Add(replacement);
		await db.SaveChangesAsync();
		DateTime capture = UtcNow().AddMinutes(1);

		AnalysisInput input = await new PostgresAnalysisInputReader(db, new FixedClock(capture)).ReadAsync(Request(imported.Id), default);

		Assert.Equal(2, input.GoogleTrendsImport!.Series.Count);
		Assert.Equal(replacement.PersistedAtUtc, input.GamePersistedAtUtc![1]);
		Assert.NotEqual(input.GoogleTrendsImport.Series[0].GamePersistedAtUtc, input.GamePersistedAtUtc[1]);
		Assert.False(input.GamePersistedAtUtc.ContainsKey(2));
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		Assert.Null(Assert.Single(snapshot.Explanation!.Games).NormalizedComponents["search_interest"]);
		Assert.Null(snapshot.Explanation.Games[0].NormalizedComponents["search_delta"]);
	}

	[Theory]
	[InlineData(49970, false)]
	[InlineData(49970, true)]
	[InlineData(49971, false)]
	public async Task AllManualPointsShareObservationBudgetWithGameAndYouTubeRows(int gameCount, bool youtube)
	{
		await using var db = fixture.CreateContext();
		DateTime now = UtcNow();
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, now, 1);
		DateTime capture = UtcNow().AddMinutes(1);
		DateTime expiry = capture.AddDays(1);
		const int BatchSize = 1000;
		int inserted = 0;
		for (int first = 1; first <= gameCount; first += BatchSize)
		{
			int last = Math.Min(first + BatchSize - 1, gameCount);
			inserted += await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO game_observations (id, semantic_key, payload_hash, universe_id, source_id, external_entity_id,
			    entity_kind, metric_key, value, unit_scale, window_start_utc, window_end_utc, observed_at_utc, collected_at_utc,
			    region, language, data_quality, provenance, adapter_version, persisted_at_utc, expires_at_utc)
			SELECT md5('search_capacity_' || entry)::uuid, md5('search_capacity_' || entry), md5('payload_' || entry),
			    1, 'roblox', '1', 'game', 'ccu', entry, 'concurrent_players', {now}, {now}, {now}, {now},
			    NULL, NULL, 'observed', 'capacity-test', 'test-v1', {now}, {expiry}
			FROM generate_series({first}, {last}) AS entry
			""");
		}
		Assert.Equal(gameCount, inserted);
		if (youtube)
		{
			ExternalEntityRow video = Video("capacity", now);
			db.ExternalEntities.Add(video);
			db.Classifications.Add(Link(video, 1, now));
			db.ExternalObservations.Add(Views(video, 100m, now, now));
			await db.SaveChangesAsync();
		}
		db.ChangeTracker.Clear();
		Task<AnalysisInput> ReadAsync() => new PostgresAnalysisInputReader(db, new FixedClock(capture)).ReadAsync(Request(imported.Id), default);
		if (gameCount + 30 + (youtube ? 1 : 0) > 50000)
		{
			Assert.Equal("analysis_observation_capacity_exceeded", (await Assert.ThrowsAsync<InvalidOperationException>(ReadAsync)).Message);
		}
		else
		{
			Assert.Equal(gameCount, (await ReadAsync()).Observations.Count);
		}
	}

	[Fact]
	public async Task ExplicitBatchPipelinePersistsCompleteScoresAndIndependentDailyWindowsWithoutRewritingOldSnapshot()
	{
		await using var db = fixture.CreateContext();
		DateTime seed = UtcNow();
		db.Games.AddRange(Game(1, seed), Game(2, seed));
		await db.SaveChangesAsync();
		GoogleTrendsImportDto imported = await ImportAsync(db, seed, 1, 2);
		DateTime capture = UtcNow().AddMinutes(1);
		for (long id = 1; id <= 2; id++)
		{
			db.GameObservations.AddRange(Visits(id, 100m, capture.AddDays(-14), seed), Visits(id, 800m, capture.AddDays(-7), seed),
				Visits(id, id == 1 ? 1500m : 2200m, capture, seed), Ccu(id, capture, seed));
			for (int index = 0; index < id; index++)
			{
				ExternalEntityRow video = Video($"game-{id}-{index}", seed);
				video.PublishedAtUtc = capture.AddDays(-7).AddMinutes(5);
				video.MetadataObservedAtUtc = capture;
				video.ChannelId = $"channel-{id}-{index}";
				db.ExternalEntities.Add(video);
				db.Classifications.Add(Link(video, id, seed));
				db.ExternalObservations.AddRange(Views(video, 100m, capture.AddDays(-7).AddMinutes(10), seed), Views(video, 800m, capture, seed));
			}
		}
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var clock = new FixedClock(capture);
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		var request = Request(imported.Id);
		Guid jobId = (await jobs.CreateAsync(request, default)).Value!.JobId;
		JobLease lease = (await queue.ClaimAsync(["analysis"], null, "search-analysis-test", TimeSpan.FromMinutes(5), default))!;

		Assert.True(await new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock).ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		AnalysisSnapshotDto snapshot = (await jobs.GetSnapshotAsync(jobId, default)).Value!;
		Assert.Equal("v6-external-interest", snapshot.AlgorithmVersion);
		foreach (GameListItemDto game in snapshot.Games)
		{
			Assert.Equal(game.UniverseId - 1m, game.PopularityScore);
			Assert.Equal(game.UniverseId - 1m, game.GrowthScore);
			Assert.Null(game.OpportunityScore);
		}
		foreach (GameScoreExplanationDto explanation in snapshot.Explanation!.Games)
		{
			Assert.Equal(explanation.UniverseId - 1m, explanation.NormalizedComponents["external_interest_score"]);
			Assert.Empty(explanation.MissingComponents["external_interest"]);
			Assert.DoesNotContain("external_interest_score", explanation.MissingComponents["opportunity"]);
			GoogleTrendsSearchEvidenceDto search = explanation.SearchIndicators!;
			Assert.Equal(imported.Id, search.ImportId);
			Assert.Equal(imported.ContextHash, search.ContextHash);
			Assert.Equal("manual_reported", search.DataQuality);
			Assert.Equal(imported.Context.RangeEndUtc, search.WindowEndUtc);
			Assert.Equal(7, search.CurrentUsablePointCount);
			Assert.Equal(7, search.PreviousUsablePointCount);
			Assert.Equal(explanation.UniverseId * 20m, search.InterestMean7d);
			Assert.Equal(explanation.UniverseId * 10m, search.Delta);
		}
		AnalysisSnapshotRow saved = await db.AnalysisSnapshots.SingleAsync();
		Assert.Equal(imported.ExpiresAtUtc, saved.ExpiresAtUtc);
		using JsonDocument json = JsonDocument.Parse(saved.InputsJson);
		Assert.Equal(imported.Id, json.RootElement.GetProperty("input").GetProperty("googleTrendsImport").GetProperty("id").GetGuid());
		Assert.Equal(imported.RawCsvSha256, json.RootElement.GetProperty("input").GetProperty("googleTrendsImport").GetProperty("rawCsvSha256").GetString());
		Assert.Equal(2, json.RootElement.GetProperty("input").GetProperty("gamePersistedAtUtc").EnumerateObject().Count());
		JsonElement policy = json.RootElement.GetProperty("parameters").GetProperty("externalInterestPolicy");
		Assert.Equal(0.50m, policy.GetProperty("searchInterestWeight").GetDecimal());
		Assert.Equal(snapshot.Explanation.ExternalInterestPolicy!.Formula, policy.GetProperty("formula").GetString());
		await ImportAsync(db, seed, 1, 2);
		AnalysisSnapshotDto unchanged = (await jobs.GetSnapshotAsync(jobId, default)).Value!;
		Assert.Equal(snapshot.Games[1].GrowthScore, unchanged.Games[1].GrowthScore);
		Assert.Equal(snapshot.Explanation.Games[1].NormalizedComponents["external_interest_score"],
			unchanged.Explanation!.Games[1].NormalizedComponents["external_interest_score"]);
		Assert.Equal(snapshot.Explanation.ExternalInterestPolicy, unchanged.Explanation.ExternalInterestPolicy);
	}

	private static async Task<GoogleTrendsImportDto> ImportAsync(TrendsDbContext db, DateTime now, params long[] ids)
	{
		DateTime end = now.Date;
		DateTime start = end.AddDays(-30);
		var csv = new StringBuilder("Day," + string.Join(',', ids.Select(id => $"Game {id}")) + "\n");
		for (int day = 0; day < 30; day++)
		{
			csv.Append(start.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
			foreach (long id in ids) { csv.Append(',').Append(id * (day >= 23 ? 20 : 10)); }
			csv.Append('\n');
		}
		var request = new GoogleTrendsImportRequestDto(Guid.NewGuid(), csv.ToString(), "https://trends.google.com/trends/explore", now, "researcher", false,
			new(start, end, "", "UTC", "web", 0, true),
			ids.Select((id, index) => new GoogleTrendsImportSeriesRequestDto(index + 1, $"Game {id}", id, "search_term", $"Game {id}")).ToArray());
		return (await new PostgresGoogleTrendsImports(db, new GoogleTrendsCsvParser(), TimeProvider.System).ImportAsync(request, default)).Value!.Import;
	}
	private static SearchImportRow Copy(SearchImportRow row, Guid id) => new()
	{
		Id = id, PayloadHash = row.PayloadHash, ContextHash = row.ContextHash, RawCsvSha256 = row.RawCsvSha256,
		RawCsv = row.RawCsv, ContentJson = row.ContentJson, SeriesCount = row.SeriesCount, PointCount = row.PointCount,
		PersistedAtUtc = row.PersistedAtUtc, ExpiresAtUtc = row.ExpiresAtUtc
	};
	private static AnalysisJobRequestDto Request(Guid? id) => new("7d", ["roblox", "youtube", "google_trends"], [], [], new([], null, null), "normal", id);
	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = "Creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};
	private static GameObservationRow Visits(long id, decimal value, DateTime observed, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"), UniverseId = id,
		SourceId = "roblox", ExternalEntityId = id.ToString(CultureInfo.InvariantCulture), EntityKind = "game", MetricKey = "visits", Value = value,
		UnitScale = "count", WindowStartUtc = observed, WindowEndUtc = observed, ObservedAtUtc = observed, CollectedAtUtc = observed,
		DataQuality = "observed", Provenance = $"roblox:{Guid.NewGuid():N}", AdapterVersion = "test-v1", PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(15)
	};
	private static GameObservationRow Ccu(long id, DateTime observed, DateTime now)
	{
		GameObservationRow row = Visits(id, id * 100m, observed, now);
		row.MetricKey = "ccu";
		row.UnitScale = "concurrent_players";
		return row;
	}
	private static ExternalEntityRow Video(string id, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SourceId = "youtube", ExternalEntityId = id, EntityKind = "video", Title = "Game gameplay",
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(15)
	};
	private static ClassificationRow Link(ExternalEntityRow video, long id, DateTime now) => new()
	{
		Id = Guid.NewGuid(), TargetKind = "external_entity", TargetId = video.Id.ToString("D"), LabelType = "game_link", LabelValue = id.ToString(CultureInfo.InvariantCulture),
		Confidence = "manual", Source = "researcher", Status = "accepted", ReviewedAtUtc = now.AddMinutes(-1), PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(15)
	};
	private static ExternalObservationRow Views(ExternalEntityRow video, decimal value, DateTime observed, DateTime now) => new()
	{
		Id = Guid.NewGuid(), EntityId = video.Id, SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		SourceId = "youtube", ExternalEntityId = video.ExternalEntityId, EntityKind = "video", MetricKey = "views", Value = value, UnitScale = "count",
		WindowStartUtc = observed, WindowEndUtc = observed, ObservedAtUtc = observed, CollectedAtUtc = observed, DataQuality = "observed",
		Provenance = $"youtube:{Guid.NewGuid():N}", AdapterVersion = "test-v1", PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(15)
	};
	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}
