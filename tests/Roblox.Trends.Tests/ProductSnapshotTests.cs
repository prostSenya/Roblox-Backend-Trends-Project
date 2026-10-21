using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualBasic.FileIO;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ProductSnapshotTests
{
	private static readonly DateTime s_anchor = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);
	private static readonly DateTime s_persisted = s_anchor.AddDays(-20);
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	[Fact]
	public void CompletePilotSnapshotExplainsNonNullOpportunityAndVerifiedPhase()
	{
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Id(1), Input());
		GameListItemDto game = snapshot.Games.Single(game => game.UniverseId == 1);
		GameScoreExplanationDto explanation = snapshot.Explanation!.Games.Single(game => game.UniverseId == 1);
		Assert.Equal(ProductAnalyticsPolicy.Version, snapshot.AlgorithmVersion);
		Assert.True(snapshot.Explanation.ProductPolicy!.Experimental);
		Assert.Equal("not_validated", snapshot.Explanation.ProductPolicy.CalibrationStatus);
		Assert.Equal("growing", game.Phase);
		Assert.Equal("high", game.Confidence);
		Assert.NotNull(game.OpportunityScore);
		Assert.Equal(.845m, game.OpportunityScore);
		Assert.Equal(.5m, explanation.NormalizedComponents["freshness_score"]);
		Assert.Equal(0m, explanation.NormalizedComponents["competition_score"]);
		Assert.Equal(1m, explanation.NormalizedComponents["confidence_score"]);
		Assert.Equal(100m, explanation.ProductEvidence!.PreviousYouTubeActivityViewsPerDay);
		Assert.True(explanation.ProductEvidence.IndependentExternalConfirmation);
		Assert.Contains("v7_pilot_not_representatively_calibrated", explanation.ProductEvidence.Reasons);
	}

	[Theory]
	[InlineData("proposed")]
	[InlineData("expired")]
	[InlineData("old_incarnation")]
	[InlineData("future_review")]
	[InlineData("evidence_not_current")]
	public void UnusableReviewedIdentityDoesNotSupplyCompetitionOrIndependentConfirmation(string mode)
	{
		AnalysisInput input = Input();
		ClassificationSuggestionDto[] labels = input.Classifications!.Select(label => label.TargetKind == "game" && label.TargetId == "1"
			&& label.LabelType is "owner_group" or "origin_group" ? mode switch
			{
				"proposed" => label with { Status = "proposed" },
				"expired" => label with { ExpiresAtUtc = s_anchor },
				"old_incarnation" => label with { Evidence = label.Evidence! with { TargetPersistedAtUtc = s_persisted.AddDays(-1) } },
				"future_review" => label with { ReviewedAtUtc = s_anchor.AddTicks(1) },
				_ => label with { EvidenceCurrent = false }
			} : label).ToArray();
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Id(1), input with { Classifications = labels });
		GameScoreExplanationDto game = snapshot.Explanation!.Games[0];
		Assert.Null(game.NormalizedComponents["competition_score"]);
		Assert.All(snapshot.Explanation.Games, row => Assert.Null(row.NormalizedComponents["competition_score"]));
		Assert.Contains("competition_scope_incomplete_no_peer_zero_imputation", game.ProductEvidence!.Reasons);
		Assert.False(game.ProductEvidence!.IndependentExternalConfirmation);
		Assert.NotEqual("high", snapshot.Games[0].Confidence);
	}

	[Fact]
	public void SameOriginAcrossPlatformsDoesNotCreateIndependentEvidence()
	{
		AnalysisInput input = Input();
		input = input with { Classifications = input.Classifications!.Select(label => label.LabelType == "origin_group"
			&& label.TargetKind == "external_entity" ? label with { LabelValue = "roblox_facts" } : label).ToArray() };
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Id(1), input);
		Assert.Equal("medium", snapshot.Games[0].Confidence);
		Assert.Equal("insufficient_history", snapshot.Games[0].Phase);
		Assert.False(snapshot.Explanation!.Games[0].ProductEvidence!.IndependentExternalConfirmation);
	}

	[Fact]
	public void PriorYoutubeGapLowersConfidenceWithoutInventingPreviousZero()
	{
		AnalysisInput input = Input();
		input = input with { ExternalObservations = input.ExternalObservations!.Where(point => point.ObservedAtUtc != s_anchor.AddDays(-14)).ToArray() };
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Id(1), input);
		GameProductEvidenceDto product = snapshot.Explanation!.Games[0].ProductEvidence!;
		Assert.Null(product.PreviousYouTubeActivityViewsPerDay);
		Assert.Equal(.5m, product.HistoryCoverage);
		Assert.Equal("medium", snapshot.Games[0].Confidence);
		Assert.False(product.IndependentExternalConfirmation);
	}

	[Fact]
	public void OfficialGameAgeIsNotReplacedWithPersistenceDate()
	{
		AnalysisInput input = Input();
		input = input with { GameCreatedAtUtc = null };
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Id(1), input);
		Assert.Null(snapshot.Explanation!.Games[0].NormalizedComponents["freshness_score"]);
		Assert.Null(snapshot.Games[0].OpportunityScore);
		Assert.Contains("creation_time_invalid_or_missing", snapshot.Explanation.Games[0].ProductEvidence!.Reasons);
	}

	[Fact]
	public void AcceptedAnomalyReviewAppliesOnlyToTheExactObservedVelocityWindow()
	{
		AnalysisInput input = Input();
		input = input with { Observations = input.Observations.Select(point => point.ExternalEntityId == "1" && point.MetricKey == "visits"
			&& point.ObservedAtUtc == s_anchor ? point with { Value = 9000m } : point).ToArray() };
		ClassificationSuggestionDto review = Label(500, "game", "1", "anomaly_review", "confirmed_change", s_persisted) with
		{
			Evidence = Evidence(s_persisted) with { EvidenceField = "visits_velocity_change", EvidenceObservedAtUtc = s_anchor,
				EvidenceWindowStartUtc = s_anchor.AddDays(-7) }
		};
		AnalysisSnapshotDto accepted = AnalysisSnapshotBuilder.Build(Id(1), input with { Classifications = [..input.Classifications!, review] });
		Assert.True(accepted.Explanation!.Games[0].ProductEvidence!.AnomalyConfirmed);
		Assert.NotEqual("insufficient_history", accepted.Games[0].Phase);
		AnalysisSnapshotDto wrongWindow = AnalysisSnapshotBuilder.Build(Id(1), input with
		{
			Classifications = [..input.Classifications!, review with { Evidence = review.Evidence! with { EvidenceWindowStartUtc = s_anchor.AddDays(-8) } }]
		});
		Assert.False(wrongWindow.Explanation!.Games[0].ProductEvidence!.AnomalyConfirmed);
		Assert.Equal("insufficient_history", wrongWindow.Games[0].Phase);
		Assert.Equal(0m, wrongWindow.Explanation.Games[0].ProductEvidence!.QualityCoverage);
	}

	[Fact]
	public void PilotEvidenceReproducesAndRoundTripsIndependentOfInputOrder()
	{
		AnalysisInput input = Input();
		AnalysisSnapshotDto first = AnalysisSnapshotBuilder.Build(Id(1), input);
		AnalysisSnapshotDto second = AnalysisSnapshotBuilder.Build(Id(1), input with
		{
			Games = input.Games.Reverse().ToArray(), Observations = input.Observations.Reverse().ToArray(),
			Classifications = input.Classifications!.Reverse().ToArray(), ExternalContent = input.ExternalContent!.Reverse().ToArray(),
			ExternalObservations = input.ExternalObservations!.Reverse().ToArray()
		});
		Assert.Equal(JsonSerializer.Serialize(first, s_json), JsonSerializer.Serialize(second, s_json));
		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(JsonSerializer.Serialize(first, s_json), s_json)!;
		Assert.Equal(JsonSerializer.Serialize(first, s_json), JsonSerializer.Serialize(restored, s_json));
	}

	[Fact]
	public void CsvIncludesExactProductPolicyComponentsAndEvidenceWhileLegacyKeepsItsSchema()
	{
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Id(1), Input());
		using var csv = new TextFieldParser(new MemoryStream(ExportFileBuilder.Build(snapshot, "csv").Content), Encoding.UTF8);
		csv.SetDelimiters(",");
		string[] header = csv.ReadFields()!;
		string[] row = csv.ReadFields()!;
		Assert.Equal(header.Length, row.Length);
		Assert.Equal(snapshot.Games[0].OpportunityScore!.Value.ToString(CultureInfo.InvariantCulture), row[Array.IndexOf(header, "opportunityScore")]);
		Assert.Equal(JsonSerializer.Serialize(snapshot.Explanation!.ProductPolicy, s_json), row[Array.IndexOf(header, "productPolicyJson")]);
		Assert.Equal(JsonSerializer.Serialize(snapshot.Explanation.Games[0].ProductEvidence, s_json), row[Array.IndexOf(header, "productEvidenceJson")]);
		AnalysisSnapshotDto legacy = snapshot with { AlgorithmVersion = "v6-external-interest",
			Explanation = snapshot.Explanation with { ProductPolicy = null,
				Games = snapshot.Explanation.Games.Select(game => game with { ProductEvidence = null }).ToArray() } };
		string legacyCsv = Encoding.UTF8.GetString(ExportFileBuilder.Build(legacy, "csv").Content);
		Assert.DoesNotContain("productPolicyJson", legacyCsv.Split('\n')[0]);
		string legacyJson = JsonSerializer.Serialize(legacy, s_json);
		Assert.DoesNotContain("productPolicy", legacyJson);
		Assert.DoesNotContain("productEvidence", legacyJson);
	}

	[Fact]
	public void ExistingYoutubeSnapshotJsonDoesNotAcquireOptionalNullFieldsOnRoundTrip()
	{
		AnalysisSnapshotDto current = AnalysisSnapshotBuilder.Build(Id(1), Input());
		AnalysisSnapshotDto legacy = current with { AlgorithmVersion = "v6-external-interest",
			Games = current.Games.Select(game => game with { OpportunityScore = null, Phase = "insufficient_history", Confidence = "low" }).ToArray(),
			Explanation = current.Explanation! with { ProductPolicy = null,
				Games = current.Explanation.Games.Select(game => game with { ProductEvidence = null }).ToArray() } };
		JsonNode baseline = JsonNode.Parse(JsonSerializer.Serialize(legacy, s_json))!;
		foreach (JsonNode? game in baseline["explanation"]!["games"]!.AsArray())
		{
			foreach (string key in new[] { "competition_score", "freshness_score", "confidence_score" })
				game!["normalizedComponents"]![key] = null;
			foreach (JsonNode? video in game!["youTubeIndicators"]!["videos"]!.AsArray())
			{
				JsonObject content = video!["content"]!.AsObject();
				foreach (string key in new[] { "description", "tags", "durationSeconds", "metadataQuality",
					"contentMetadataObservedAtUtc", "contentMetadataProvenance" }) content.Remove(key);
			}
		}
		string legacyJson = baseline.ToJsonString(s_json);
		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(legacyJson, s_json)!;
		Assert.Equal(legacyJson, JsonSerializer.Serialize(restored, s_json));
	}

	private static AnalysisInput Input()
	{
		GameListItemDto[] games = Enumerable.Range(1, 3).Select(id => new GameListItemDto(id, $"Game {id}", "Display name",
			null, null, null, null, null, null, null, "insufficient_history", "low")).ToArray();
		var observations = new List<ObservationDto>();
		var labels = new List<ClassificationSuggestionDto>();
		var contents = new List<ExternalContentDto>();
		var external = new List<ObservationDto>();
		for (int id = 1; id <= 3; id++)
		{
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "game", "ccu", 400m - id * 100m, s_anchor));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "game", "visits", 1300m, s_anchor.AddDays(-14)));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "game", "visits", 2000m, s_anchor.AddDays(-7)));
			observations.Add(Point("roblox", id.ToString(CultureInfo.InvariantCulture), "game", "visits", id == 1 ? 3400m : id == 2 ? 3050m : 2770m, s_anchor));
			string target = id.ToString(CultureInfo.InvariantCulture);
			labels.Add(Label(id * 10, "game", target, "mechanic", id == 1 ? "unique" : "shared", s_persisted));
			labels.Add(Label(id * 10 + 1, "game", target, "theme", "adventure", s_persisted));
			labels.Add(Label(id * 10 + 2, "game", target, "social_format", "cooperative", s_persisted));
			labels.Add(Label(id * 10 + 3, "game", target, "owner_group", $"owner_{id}", s_persisted));
			labels.Add(Label(id * 10 + 4, "game", target, "origin_group", "roblox_facts", s_persisted));
			Guid contentId = Id(100 + id);
			contents.Add(new ExternalContentDto(contentId, "youtube", $"video{id}", "video", $"Video {id}", null,
				s_persisted, s_anchor.AddDays(20), id == 3 ? s_anchor.AddDays(-1) : s_anchor.AddDays(-20), $"channel{id}", s_anchor, "fixture"));
			labels.Add(Label(id * 10 + 5, "external_entity", contentId.ToString("D"), "game_link", target, s_persisted));
			labels.Add(Label(id * 10 + 6, "external_entity", contentId.ToString("D"), "origin_group", $"independent_{id}", s_persisted));
			if (id < 3)
			{
				external.Add(Point("youtube", $"video{id}", "video", "views", 0m, s_anchor.AddDays(-14)));
				external.Add(Point("youtube", $"video{id}", "video", "views", id == 1 ? 700m : 350m, s_anchor.AddDays(-7)));
			}
			external.Add(Point("youtube", $"video{id}", "video", "views", id == 1 ? 2100m : id == 2 ? 1050m : 70m, s_anchor));
		}
		DateTime end = s_anchor.Date;
		DateTime start = end.AddDays(-30);
		GoogleTrendsImportSeriesDto[] series = Enumerable.Range(1, 3).Select(id => new GoogleTrendsImportSeriesDto(id,
			$"Game {id}", id, "search_term", $"Game {id}", s_persisted, Enumerable.Range(0, 30).Select(day =>
			{
				DateTime date = start.AddDays(day);
				int value = date >= end.AddDays(-7) ? id == 1 ? 90 : id == 2 ? 50 : 20 : id == 1 ? 50 : id == 2 ? 30 : 10;
				return new GoogleTrendsImportPointDto(date, date.AddDays(1), value, value.ToString(CultureInfo.InvariantCulture), "index", false);
			}).ToArray())).ToArray();
		var batch = new GoogleTrendsImportDto(Id(200), "google_trends", "manual_reported", "google_trends_web_relative_interest_v1",
			new string('a', 64), new string('b', 64), "https://trends.google.com/trends/explore?q=Game", s_anchor.AddHours(-2), "reviewer",
			new GoogleTrendsImportContextDto(start, end, "", "UTC", "web", 0, true), series, s_anchor.AddHours(-1), s_anchor.AddDays(10));
		return new AnalysisInput(new AnalysisJobRequestDto("7d", ["roblox", "youtube", "google_trends"], [], [],
			new AnalysisFilterDto([], null, null), "normal", batch.Id), s_anchor, s_anchor.AddDays(-7), s_anchor, s_anchor.AddDays(10),
			games, observations, labels, contents, external, batch, games.ToDictionary(game => game.UniverseId, _ => s_persisted),
			games.ToDictionary(game => game.UniverseId, _ => s_anchor.AddDays(-22.5)));
	}

	private static Guid Id(int value) => Guid.Parse($"00000000-0000-0000-0000-{value:000000000000}");

	private static ClassificationEvidenceDto Evidence(DateTime parent) => new("manual_review", "v7-pilot", "retained evidence",
		"Fixture", parent, EvidenceField: "manual_review", EvidenceText: "Explicit human-reviewed fixture attribution", EvidenceObservedAtUtc: s_anchor);

	private static ClassificationSuggestionDto Label(int id, string targetKind, string targetId, string type, string value, DateTime parent) =>
		new(Id(id), targetKind, targetId, type, value, "high", "manual", "accepted", Evidence(parent), "reviewer", s_anchor,
			"Fixture reviewed", s_anchor.AddDays(-1), s_anchor.AddDays(20));

	private static ObservationDto Point(string source, string id, string kind, string metric, decimal value, DateTime at) =>
		new(source, id, kind, metric, value, metric == "ccu" ? "concurrent_players" : "count", at, at, at, at, null, null,
			"observed", "fixture", source + "-v1");
}
