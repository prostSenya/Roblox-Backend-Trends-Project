using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Adapters.GoogleTrends;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class SnapshotReplayTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task PersistedInputReproducesEntireSnapshotAfterLiveFactsLabelsAndMetadataChange()
	{
		// Pick the UTC date once; all analytic timestamps share its fixed noon anchor.
		// Queue leases still use real database time, so retained fixture expiry stays near the run date.
		DateTime captureUtc = DateTime.UtcNow.Date.AddHours(12);
		DateTime seedUtc = captureUtc.AddMinutes(-1);
		var clock = new FixedClock(captureUtc);
		Guid importId;
		await using (var seed = fixture.CreateContext(clock))
		{
			seed.Games.AddRange(Game(1, seedUtc), Game(2, seedUtc));
			await seed.SaveChangesAsync();
			importId = await SeedSearchImportAsync(seed, seedUtc);
			for (long id = 1; id <= 2; id++)
			{
				seed.Classifications.Add(Label(id, seedUtc));
				seed.GameObservations.AddRange(
					GamePoint(id, "visits", 100m, captureUtc.AddDays(-14), seedUtc),
					GamePoint(id, "visits", 800m, captureUtc.AddDays(-7), seedUtc),
					GamePoint(id, "visits", id == 1 ? 1500m : 2200m, captureUtc, seedUtc),
					GamePoint(id, "ccu", id * 100m, captureUtc, seedUtc));
				for (int index = 0; index < id; index++)
				{
					ExternalEntityRow video = Video(id, index, captureUtc, seedUtc);
					seed.ExternalEntities.Add(video);
					seed.Classifications.Add(Link(video, id, seedUtc));
					seed.ExternalObservations.AddRange(
						Views(video, 100m, captureUtc.AddDays(-7).AddMinutes(10), seedUtc),
						Views(video, 800m, captureUtc, seedUtc));
				}
			}
			await seed.SaveChangesAsync();
		}

		var request = new AnalysisJobRequestDto("7d", ["roblox", "youtube", "google_trends"], [], [],
			new AnalysisFilterDto([], null, null), "normal", importId);
		Guid snapshotId;
		AnalysisSnapshotDto original;
		string savedInputs;
		DateTime savedExpiryUtc;
		await using (var execution = fixture.CreateContext(clock))
		{
			var queue = new PostgresJobQueue(execution);
			var store = new PostgresSnapshotStore(execution);
			var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(execution), store);
			snapshotId = (await jobs.CreateAsync(request, default)).Value!.JobId;
			JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null,
				"snapshot-replay-test", TimeSpan.FromMinutes(5), default));
			var handler = new AnalysisJobHandler(new PostgresAnalysisInputReader(execution, clock), store, clock);

			Assert.True(await handler.ExecuteAsync(lease, default));
			execution.ChangeTracker.Clear();
			original = Assert.IsType<AnalysisSnapshotDto>(await store.ReadAsync(snapshotId, default));
			AnalysisSnapshotRow persisted = await execution.AnalysisSnapshots.AsNoTracking()
				.SingleAsync(row => row.SnapshotId == snapshotId);
			savedInputs = persisted.InputsJson;
			savedExpiryUtc = persisted.ExpiresAtUtc;
			Assert.Equal("completed", (await jobs.GetStatusAsync(snapshotId, default)).Value!.Status);
		}

		Assert.Equal(TrendScoreCalculator.AlgorithmVersion, original.AlgorithmVersion);
		Assert.Equal(new decimal?[] { 0m, 1m }, original.Games.Select(game => game.PopularityScore));
		Assert.Equal(new decimal?[] { 0m, 1m }, original.Games.Select(game => game.GrowthScore));
		AnalysisExplanationDto originalExplanation = Assert.IsType<AnalysisExplanationDto>(original.Explanation);
		Assert.All(originalExplanation.Games, game =>
		{
			Assert.NotNull(game.TemporalEvidence!.Acceleration!.VelocityChangePerDay);
			Assert.NotNull(game.YouTubeIndicators!.ActivityViewsPerDay);
			Assert.Equal(importId, game.SearchIndicators!.ImportId);
			Assert.Equal(7, game.SearchIndicators.CurrentUsablePointCount);
			Assert.Empty(game.MissingComponents["popularity"]);
			Assert.Empty(game.MissingComponents["growth"]);
		});

		// Corrections are confined to the disposable fixture; the archived input must remain self-contained.
		await using (var mutation = fixture.CreateContext(clock))
		{
			Assert.Equal(1, await mutation.Games.Where(game => game.UniverseId == 1)
				.ExecuteUpdateAsync(update => update.SetProperty(game => game.Name, "Renamed live game")));
			Assert.Equal(1, await mutation.GameObservations.Where(row => row.UniverseId == 1
				&& row.MetricKey == "ccu" && row.ObservedAtUtc == captureUtc)
				.ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, 900m)));
			Assert.Equal(1, await mutation.GameObservations.Where(row => row.UniverseId == 1
				&& row.MetricKey == "visits" && row.ObservedAtUtc == captureUtc)
				.ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, 10000m)));
			Assert.Equal(1, await mutation.Classifications.Where(row => row.TargetKind == "game" && row.TargetId == "1")
				.ExecuteUpdateAsync(update => update.SetProperty(row => row.LabelValue, "survival")));
			Assert.Equal(1, await mutation.Classifications.Where(row => row.LabelType == "game_link" && row.LabelValue == "1")
				.ExecuteUpdateAsync(update => update.SetProperty(row => row.Status, "rejected")));
			Assert.Equal(1, await mutation.ExternalEntities.Where(row => row.ExternalEntityId == "game-1-0")
				.ExecuteUpdateAsync(update => update.SetProperty(row => row.Title, "Changed live title")
					.SetProperty(row => row.ChannelId, "changed-live-channel")));
			Assert.Equal(1, await mutation.ExternalObservations.Where(row => row.ExternalEntityId == "game-1-0"
				&& row.ObservedAtUtc == captureUtc)
				.ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, 9000m)));
		}

		using JsonDocument envelope = JsonDocument.Parse(savedInputs);
		Assert.Equal(original.AlgorithmVersion, envelope.RootElement.GetProperty("algorithmVersion").GetString());
		JsonElement parameters = envelope.RootElement.GetProperty("parameters");
		Assert.Equal(originalExplanation.Normalization, parameters.GetProperty("normalization").GetString());
		Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(originalExplanation.TemporalPolicy, s_json),
			JsonNode.Parse(parameters.GetProperty("temporalPolicy").GetRawText())));
		AnalysisInput restoredInput = Assert.IsType<AnalysisInput>(
			envelope.RootElement.GetProperty("input").Deserialize<AnalysisInput>(s_json));
		Assert.Equal(savedExpiryUtc, restoredInput.EarliestExpiryUtc);
		Assert.Equal(captureUtc, restoredInput.CapturedAtUtc);
		Assert.Equal(importId, restoredInput.GoogleTrendsImport!.Id);
		Assert.Equal(3, restoredInput.ExternalContent!.Count);
		Assert.Equal(6, restoredInput.ExternalObservations!.Count);
		Assert.Equal(5, restoredInput.Classifications!.Count);

		AnalysisSnapshotDto replayed = AnalysisSnapshotBuilder.Build(snapshotId, restoredInput);
		// jsonb may reorder object keys; semantic equality still compares every nested value and array order.
		Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(original, s_json),
			JsonSerializer.SerializeToNode(replayed, s_json)), "Replay differs from the stored full snapshot and explanation.");
		Assert.True(JsonNode.DeepEquals(JsonNode.Parse(envelope.RootElement.GetProperty("explanation").GetRawText()),
			JsonSerializer.SerializeToNode(replayed.Explanation, s_json)));

		await using var verification = fixture.CreateContext(clock);
		AnalysisInput currentInput = await new PostgresAnalysisInputReader(verification, clock).ReadAsync(request, default);
		AnalysisSnapshotDto current = AnalysisSnapshotBuilder.Build(snapshotId, currentInput);
		GameListItemDto currentGame = current.Games.Single(game => game.UniverseId == 1);
		Assert.Equal("Renamed live game", currentGame.Name);
		Assert.Equal("survival", currentGame.MainMechanic);
		Assert.Equal(900, currentGame.CcuNow);
		Assert.NotEqual(original.Games[0].PopularityScore, currentGame.PopularityScore);
		Assert.False(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(original, s_json),
			JsonSerializer.SerializeToNode(current, s_json)));
		AnalysisSnapshotDto reread = Assert.IsType<AnalysisSnapshotDto>(
			await new PostgresSnapshotStore(verification).ReadAsync(snapshotId, default));
		Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(original, s_json),
			JsonSerializer.SerializeToNode(reread, s_json)));
		Assert.Equal(savedInputs, (await verification.AnalysisSnapshots.AsNoTracking()
			.SingleAsync(row => row.SnapshotId == snapshotId)).InputsJson);
	}

	private static async Task<Guid> SeedSearchImportAsync(TrendsDbContext db, DateTime nowUtc)
	{
		DateTime endUtc = nowUtc.Date;
		DateTime startUtc = endUtc.AddDays(-30);
		var csv = new StringBuilder("Day,Game 1,Game 2\n");
		for (int day = 0; day < 30; day++)
		{
			int value = day >= 23 ? 20 : 10;
			csv.Append(startUtc.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
				.Append(',').Append(value).Append(',').Append(value * 2).Append('\n');
		}
		var request = new GoogleTrendsImportRequestDto(Guid.NewGuid(), csv.ToString(),
			"https://trends.google.com/trends/explore", nowUtc, "replay-researcher", false,
			new GoogleTrendsImportContextDto(startUtc, endUtc, "", "UTC", "web", 0, true),
			[new(1, "Game 1", 1, "search_term", "Game 1"), new(2, "Game 2", 2, "search_term", "Game 2")]);
		// The importer deliberately rechecks the real database clock. Seed its validated immutable
		// result here so this replay test controls every analytic window, including across UTC midnight.
		ParsedGoogleTrendsImport parsed = Assert.IsType<ParsedGoogleTrendsImport>(
			new GoogleTrendsCsvParser().Parse(request, nowUtc).Value);
		DateTime parentPersistedUtc = nowUtc.AddDays(-1);
		DateTime expiresUtc = nowUtc.AddDays(10);
		GoogleTrendsImportSeriesDto[] series = parsed.Series
			.Select(item => item with { GamePersistedAtUtc = parentPersistedUtc }).ToArray();
		var content = new GoogleTrendsImportDto(request.ImportId, "google_trends", "manual_reported",
			"google_trends_web_relative_interest_v1", parsed.ContextHash, parsed.RawCsvSha256,
			request.SourceUrl, request.ExportedAtUtc, request.ImportedBy, parsed.Context, series, nowUtc, expiresUtc);
		db.SearchImports.Add(new SearchImportRow
		{
			Id = content.Id, PayloadHash = parsed.PayloadHash, ContextHash = parsed.ContextHash,
			RawCsvSha256 = parsed.RawCsvSha256, RawCsv = request.CsvText,
			ContentJson = JsonSerializer.Serialize(content, s_json), SeriesCount = series.Length,
			PointCount = series.Sum(item => item.Points.Count), PersistedAtUtc = nowUtc, ExpiresAtUtc = expiresUtc
		});
		await db.SaveChangesAsync();
		return content.Id;
	}

	private static GameRow Game(long id, DateTime nowUtc) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = $"Creator {id}", FirstSeenAtUtc = nowUtc.AddDays(-1),
		PersistedAtUtc = nowUtc.AddDays(-1), ExpiresAtUtc = nowUtc.AddDays(10)
	};

	private static ClassificationRow Label(long id, DateTime nowUtc) => new()
	{
		Id = Guid.NewGuid(), TargetKind = "game", TargetId = id.ToString(CultureInfo.InvariantCulture),
		LabelType = "mechanic", LabelValue = "simulator", Confidence = "manual", Source = "reviewed-fixture",
		Status = "accepted", ReviewedBy = "researcher", ReviewedAtUtc = nowUtc.AddMinutes(-1),
		EvidenceJson = JsonSerializer.Serialize(new ClassificationEvidenceDto("manual_proposal", "manual-v1",
			"Reviewed gameplay", $"Game {id}", nowUtc.AddDays(-1))),
		PersistedAtUtc = nowUtc.AddDays(-1), ExpiresAtUtc = nowUtc.AddDays(10)
	};

	private static GameObservationRow GamePoint(long id, string metric, decimal value, DateTime observedUtc, DateTime nowUtc) => new()
	{
		Id = Guid.NewGuid(), SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		UniverseId = id, SourceId = "roblox", ExternalEntityId = id.ToString(CultureInfo.InvariantCulture), EntityKind = "game",
		MetricKey = metric, Value = value, UnitScale = metric == "ccu" ? "concurrent_players" : "count",
		WindowStartUtc = observedUtc, WindowEndUtc = observedUtc, ObservedAtUtc = observedUtc, CollectedAtUtc = observedUtc,
		DataQuality = "observed", Provenance = $"fixture:roblox:{id}:{metric}:{observedUtc:O}", AdapterVersion = "replay-v1",
		PersistedAtUtc = nowUtc.AddDays(-1), ExpiresAtUtc = nowUtc.AddDays(15)
	};

	private static ExternalEntityRow Video(long gameId, int index, DateTime captureUtc, DateTime nowUtc) => new()
	{
		Id = Guid.NewGuid(), SourceId = "youtube", ExternalEntityId = $"game-{gameId}-{index}", EntityKind = "video",
		Title = $"Game {gameId} gameplay", Url = $"https://example.test/video/{gameId}/{index}",
		PublishedAtUtc = captureUtc.AddDays(-7).AddMinutes(5), MetadataObservedAtUtc = captureUtc,
		ChannelId = $"channel-{gameId}-{index}", MetadataProvenance = "fixture:youtube:snippet",
		PersistedAtUtc = nowUtc.AddDays(-1), ExpiresAtUtc = nowUtc.AddDays(15)
	};

	private static ClassificationRow Link(ExternalEntityRow video, long gameId, DateTime nowUtc) => new()
	{
		Id = Guid.NewGuid(), TargetKind = "external_entity", TargetId = video.Id.ToString("D"), LabelType = "game_link",
		LabelValue = gameId.ToString(CultureInfo.InvariantCulture), Confidence = "manual", Source = "reviewed-fixture",
		Status = "accepted", ReviewedBy = "researcher", ReviewedAtUtc = nowUtc.AddMinutes(-1),
		EvidenceJson = JsonSerializer.Serialize(new ClassificationEvidenceDto("game_title_phrase", "title-phrases-v1",
			$"Game {gameId}", video.Title, video.PersistedAtUtc, $"Game {gameId}", nowUtc.AddDays(-1))),
		PersistedAtUtc = nowUtc.AddDays(-1), ExpiresAtUtc = nowUtc.AddDays(15)
	};

	private static ExternalObservationRow Views(ExternalEntityRow video, decimal value, DateTime observedUtc, DateTime nowUtc) => new()
	{
		Id = Guid.NewGuid(), EntityId = video.Id, SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		SourceId = "youtube", ExternalEntityId = video.ExternalEntityId, EntityKind = "video", MetricKey = "views", Value = value,
		UnitScale = "count", WindowStartUtc = observedUtc, WindowEndUtc = observedUtc, ObservedAtUtc = observedUtc,
		CollectedAtUtc = observedUtc, DataQuality = "observed", Provenance = $"fixture:youtube:{video.ExternalEntityId}:{observedUtc:O}",
		AdapterVersion = "replay-v1", PersistedAtUtc = nowUtc.AddDays(-1), ExpiresAtUtc = nowUtc.AddDays(15)
	};

	private sealed class FixedClock(DateTime nowUtc) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(nowUtc);
	}
}
