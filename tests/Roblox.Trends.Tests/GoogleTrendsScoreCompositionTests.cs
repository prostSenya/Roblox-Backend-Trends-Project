using System.Globalization;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GoogleTrendsScoreCompositionTests
{
	private static readonly DateTime s_now = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void SearchUsesExactlyItsExistingTenPercentWeightInBothScores()
	{
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), Input());
		Assert.Equal(new decimal?[] { 0.10m, 0.90m }, snapshot.Games.Select(game => game.PopularityScore));
		Assert.Equal(new decimal?[] { 0.10m, 0.90m }, snapshot.Games.Select(game => game.GrowthScore));
		Assert.Equal(new decimal?[] { 20m, -10m }, snapshot.Explanation!.Games.Select(game => game.SearchIndicators!.Delta));
		Assert.Equal(new[] { "emerging", "insufficient_history" }, snapshot.Games.Select(game => game.Phase));
		Assert.All(snapshot.Games, game =>
		{
			Assert.Null(game.OpportunityScore);
			Assert.Equal("low", game.Confidence);
		});
		Assert.Equal(172800, snapshot.Explanation.SearchPolicy!.MaximumAgeSeconds);
	}

	[Fact]
	public void ImportCannotBeUsedWithoutExplicitSelectionAndWeightsAreNotRedistributed()
	{
		AnalysisInput input = Input();
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input with
		{
			Request = input.Request with { GoogleTrendsImportId = null }
		});
		Assert.All(snapshot.Games, game =>
		{
			Assert.Null(game.PopularityScore);
			Assert.Null(game.GrowthScore);
		});
		Assert.All(snapshot.Explanation!.Games, game =>
		{
			Assert.Null(game.SearchIndicators!.InterestMean7d);
			Assert.Null(game.NormalizedComponents["search_delta"]);
			Assert.Contains("search_interest", game.MissingComponents["popularity"]);
		});
	}

	[Fact]
	public void ExternalInterestUsesExistingComponentsWithoutRenormalizingTheAggregate()
	{
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), Input());
		Assert.All(snapshot.Explanation!.Games, game =>
		{
			Assert.Equal(0.5m, game.NormalizedComponents["external_interest_score"]);
			Assert.Empty(game.MissingComponents["external_interest"]);
			Assert.Equal(new[] { "competition_score", "freshness_score" }, game.MissingComponents["opportunity"]);
			Assert.Equal(0m, game.NormalizedComponents["confidence_score"]);
			Assert.Equal(0m, game.ProductEvidence!.IndependenceCoverage);
			Assert.NotEqual(game.TemporalEvidence!.ComparisonAtUtc, game.SearchIndicators!.WindowEndUtc);
		});
		Assert.Equal(0.50m, snapshot.Explanation.ExternalInterestPolicy!.YouTubeActivityWeight);
		Assert.Equal(0.50m, snapshot.Explanation.ExternalInterestPolicy.SearchInterestWeight);
		Assert.Contains("external_interest_does_not_establish_independent_sources", snapshot.Explanation.Limitations);
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void ExternalInterestKeepsMissingSourceCausesAndDoesNotRedistributeWeights(bool missingYoutube, bool missingSearch)
	{
		AnalysisInput input = Input();
		input = input with
		{
			ExternalObservations = missingYoutube ? [] : input.ExternalObservations,
			Request = input.Request with { GoogleTrendsImportId = missingSearch ? null : input.Request.GoogleTrendsImportId }
		};
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		Assert.All(snapshot.Explanation!.Games, game =>
		{
			Assert.Null(game.NormalizedComponents["external_interest_score"]);
			Assert.Equal(missingYoutube, game.MissingComponents["external_interest"].Contains("youtube_activity"));
			Assert.Equal(missingSearch, game.MissingComponents["external_interest"].Contains("search_interest"));
			Assert.Contains("external_interest_score", game.MissingComponents["opportunity"]);
		});
	}

	[Fact]
	public void ConstantSearchCohortRemainsUnknownDespiteCompleteRawValuesAndYoutube()
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		input = input with { GoogleTrendsImport = batch with
		{
			Series = batch.Series.Select(series => series with { Points = batch.Series[0].Points }).ToArray()
		} };
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		Assert.All(snapshot.Explanation!.Games, game =>
		{
			Assert.Equal(80m, game.SearchIndicators!.InterestMean7d);
			Assert.NotNull(game.NormalizedComponents["youtube_activity"]);
			Assert.Null(game.NormalizedComponents["search_interest"]);
			Assert.Null(game.NormalizedComponents["external_interest_score"]);
			Assert.Equal(new[] { "search_interest" }, game.MissingComponents["external_interest"]);
		});
	}

	private static AnalysisInput Input()
	{
		DateTime end = s_now.Date;
		Guid importId = Guid.Parse("11111111-2222-3333-4444-555555555555");
		var context = new GoogleTrendsImportContextDto(end.AddDays(-30), end, "", "UTC", "web", 0, true);
		var series = new List<GoogleTrendsImportSeriesDto>();
		var observations = new List<ObservationDto>();
		var content = new List<ExternalContentDto>();
		var external = new List<ObservationDto>();
		var links = new List<ClassificationSuggestionDto>();
		var games = new List<GameListItemDto>();
		foreach (long id in new long[] { 1, 2 })
		{
			games.Add(new(id, $"Game {id}", "Creator", null, null, null, null, null, null, null, "insufficient_history", "low"));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "ccu", id * 100m, s_now));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "visits", 0m, s_now.AddDays(-14)));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "visits", id * 350m, s_now.AddDays(-7)));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "visits", id * 1050m, s_now));
			GoogleTrendsImportPointDto[] points = Enumerable.Range(0, 30).Select(day =>
			{
				decimal value = day >= 23 ? id == 1 ? 80m : 20m : day >= 16 ? id == 1 ? 60m : 30m : 50m;
				DateTime start = end.AddDays(day - 30);
				return new GoogleTrendsImportPointDto(start, start.AddDays(1), value, value.ToString(CultureInfo.InvariantCulture), "index", false);
			}).ToArray();
			series.Add(new((int)id, $"Game {id}", id, "search_term", $"Game {id}", s_now.AddDays(-1), points));
			for (int index = 0; index < id; index++)
			{
				Guid videoId = Guid.NewGuid();
				string externalId = $"video-{id}-{index}";
				// A baseline ten minutes after the nominal target is after publication and within tolerance.
				content.Add(new(videoId, "youtube", externalId, "video", "Gameplay", "https://example.test/video",
					s_now.AddHours(-1), s_now.AddDays(1), s_now.AddDays(-7).AddMinutes(5), $"channel-{id}-{index}", s_now, "test snippet"));
				external.Add(Point("youtube", externalId, "views", 0m, s_now.AddDays(-7).AddMinutes(10)));
				external.Add(Point("youtube", externalId, "views", 700m, s_now));
				links.Add(new(Guid.NewGuid(), "external_entity", videoId.ToString("D"), "game_link", id.ToString(CultureInfo.InvariantCulture),
					"manual", "manual", "accepted", null, "Researcher", s_now.AddMinutes(-10), null, s_now.AddHours(-1), s_now.AddDays(1)));
			}
		}
		var batch = new GoogleTrendsImportDto(importId, "google_trends", "manual_reported", "google_trends_web_relative_interest_v1",
			new string('a', 64), new string('b', 64), "https://trends.google.com/trends/explore", s_now.AddMinutes(-5), "Researcher",
			context, series, s_now.AddMinutes(-1), s_now.AddDays(1));
		var request = new AnalysisJobRequestDto("7d", ["roblox", "youtube", "google_trends"], [], [], new([], null, null), "normal", importId);
		return new(request, s_now, s_now.AddDays(-7), s_now, s_now.AddDays(1), games, observations, links, content, external,
			batch, new Dictionary<long, DateTime> { [1] = s_now.AddDays(-1), [2] = s_now.AddDays(-1) });
	}

	private static ObservationDto Point(string source, string id, string metric, decimal value, DateTime at) =>
		new(source, id, source == "roblox" ? "game" : "video", metric, value, metric == "ccu" ? "concurrent_players" : "count",
			at, at, at, at, null, null, "observed", "test observed point", source == "roblox" ? "roblox-v1" : "youtube-data-v3.2");
}
