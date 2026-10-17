using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.VisualBasic.FileIO;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Export.Tests;

public sealed class GoogleDriveExportTests
{
	private static readonly DateTime s_nowUtc = new(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void JsonExportPreservesExplanationAndExactNumbers()
	{
		AnalysisSnapshotDto snapshot = Snapshot();

		ExportFile file = ExportFileBuilder.Build(snapshot, "json");

		Assert.Equal("application/json", file.MimeType);
		Assert.EndsWith(".json", file.Name);
		using var document = JsonDocument.Parse(file.Content);
		Assert.Equal(snapshot.Games[0].VisitsDelta7d, document.RootElement.GetProperty("games")[0].GetProperty("visitsDelta7d").GetDecimal());
		Assert.Equal("within-scale", document.RootElement.GetProperty("explanation").GetProperty("normalization").GetString());
		Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("games")[0].GetProperty("popularityScore").ValueKind);
	}

	[Fact]
	public void CsvIsRfc4180CompatibleAndFormulaSafeWithoutChangingNumericSemantics()
	{
		CultureInfo previousCulture = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
			AnalysisSnapshotDto snapshot = Snapshot();
			GameListItemDto original = snapshot.Games[0];
			snapshot = snapshot with
			{
				Games = [original with { Name = "=HYPERLINK(\"evil\",\"x\")\r\nnext", DeveloperName = "  @SUM(1,2)", MainMechanic = "+1" }]
			};

			ExportFile file = ExportFileBuilder.Build(snapshot, "csv");

			using var reader = new TextFieldParser(new MemoryStream(file.Content), Encoding.UTF8)
			{
				HasFieldsEnclosedInQuotes = true,
				TrimWhiteSpace = false
			};
			reader.SetDelimiters(",");
			string[] header = Assert.IsType<string[]>(reader.ReadFields());
			string[] values = Assert.IsType<string[]>(reader.ReadFields());
			Assert.Equal(header.Length, values.Length);
			Assert.Equal("'=HYPERLINK(\"evil\",\"x\")\r\nnext", values[Array.IndexOf(header, "name")]);
			Assert.Equal("'  @SUM(1,2)", values[Array.IndexOf(header, "developerName")]);
			Assert.Equal("'+1", values[Array.IndexOf(header, "mainMechanic")]);
			Assert.Equal(original.VisitsDelta7d!.Value.ToString(CultureInfo.InvariantCulture), values[Array.IndexOf(header, "visitsDelta7d")]);
			Assert.Equal(string.Empty, values[Array.IndexOf(header, "popularityScore")]);
			Assert.Equal("0", values[Array.IndexOf(header, "ccuNow")]);
			Assert.True(reader.EndOfData);
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void CsvExposesActualTemporalWindowAndProvenance(bool approximate)
	{
		AnalysisSnapshotDto snapshot = TemporalSnapshot(approximate);
		GameTemporalEvidenceDto evidence = snapshot.Explanation!.Games[0].TemporalEvidence!;
		ExportFile file = ExportFileBuilder.Build(snapshot, "csv");

		using var reader = new TextFieldParser(new MemoryStream(file.Content), Encoding.UTF8) { TrimWhiteSpace = false };
		reader.SetDelimiters(",");
		string[] header = Assert.IsType<string[]>(reader.ReadFields());
		string[] values = Assert.IsType<string[]>(reader.ReadFields());
		Assert.Equal(header.Length, values.Length);
		Assert.Equal("snapshotId,algorithmVersion,createdAtUtc,periodStartUtc,periodEndUtc,universeId,name,developerName,mainMechanic,theme,visitsDelta7d,ccuNow,popularityScore,growthScore,opportunityScore,phase,confidence", string.Join(',', header.Take(17)));
		Assert.Equal(evidence.Ccu!.ObservedAtUtc.ToString("O", CultureInfo.InvariantCulture), Value("ccuObservedAtUtc"));
		Assert.Equal(evidence.VisitsBaseline!.ObservedAtUtc.ToString("O", CultureInfo.InvariantCulture), Value("visitsBaselineAtUtc"));
		Assert.Equal(evidence.VisitsCurrent!.ObservedAtUtc.ToString("O", CultureInfo.InvariantCulture), Value("visitsCurrentAtUtc"));
		Assert.Equal(evidence.VisitsElapsedSeconds!.Value.ToString(CultureInfo.InvariantCulture), Value("visitsElapsedSeconds"));
		Assert.Equal(evidence.BaselineOffsetSeconds!.Value.ToString(CultureInfo.InvariantCulture), Value("visitsBaselineOffsetSeconds"));
		Assert.Equal(evidence.VisitsVelocityPerDay!.Value.ToString(CultureInfo.InvariantCulture), Value("visitsVelocityPerDay"));
		Assert.Equal(approximate ? "true" : "false", Value("visitsWindowApproximate"));
		Assert.Equal("900", Value("maximumCurrentAgeSeconds"));
		Assert.Equal("900", Value("baselineToleranceSeconds"));
		Assert.Equal("604800", Value("visitsWindowSeconds"));
		Assert.Equal("nearest; ties earlier", Value("baselineSelection"));
		Assert.Equal("visits/day", Value("velocityUnit"));
		using var evidenceJson = JsonDocument.Parse(Value("temporalEvidenceJson"));
		Assert.Equal(evidence.VisitsCurrent.Provenance, evidenceJson.RootElement.GetProperty("visitsCurrent").GetProperty("provenance").GetString());
		Assert.Equal("roblox", evidenceJson.RootElement.GetProperty("visitsCurrent").GetProperty("sourceId").GetString());
		Assert.Equal(evidence.ComparisonAtUtc, evidenceJson.RootElement.GetProperty("comparisonAtUtc").GetDateTime());
		Assert.True(reader.EndOfData);

		string Value(string column) => values[Array.IndexOf(header, column)];
	}

	[Fact]
	public void JsonExportPreservesTemporalPolicyAndFullObservationEvidence()
	{
		AnalysisSnapshotDto snapshot = TemporalSnapshot(true);

		ExportFile file = ExportFileBuilder.Build(snapshot, "json");

		AnalysisSnapshotDto restored = Assert.IsType<AnalysisSnapshotDto>(JsonSerializer.Deserialize<AnalysisSnapshotDto>(file.Content, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
		Assert.Equal(snapshot.Explanation!.TemporalPolicy, restored.Explanation!.TemporalPolicy);
		Assert.Equal(snapshot.Explanation.Games[0].TemporalEvidence, restored.Explanation.Games[0].TemporalEvidence);
		Assert.Equal("v2-windowed-minmax", restored.AlgorithmVersion);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void HistoricalSnapshotsWithoutTemporalFieldsRemainExportable(bool hasExplanation)
	{
		AnalysisSnapshotDto original = Snapshot() with { AlgorithmVersion = "v1-minmax" };
		original = original with
		{
			Explanation = original.Explanation! with
			{
				Games = [new GameScoreExplanationDto(1, new Dictionary<string, decimal?>(), new Dictionary<string, IReadOnlyList<string>>(), [])]
			}
		};
		JsonObject historicalJson = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(original, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
		if (hasExplanation)
		{
			JsonObject explanation = Assert.IsType<JsonObject>(historicalJson["explanation"]);
			explanation.Remove("temporalPolicy");
			Assert.IsType<JsonObject>(explanation["games"]![0]).Remove("temporalEvidence");
		}
		else
		{
			historicalJson.Remove("explanation");
		}
		AnalysisSnapshotDto restored = Assert.IsType<AnalysisSnapshotDto>(historicalJson.Deserialize<AnalysisSnapshotDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web)));

		ExportFile file = ExportFileBuilder.Build(restored, "csv");

		using var reader = new TextFieldParser(new MemoryStream(file.Content), Encoding.UTF8);
		reader.SetDelimiters(",");
		string[] header = Assert.IsType<string[]>(reader.ReadFields());
		string[] values = Assert.IsType<string[]>(reader.ReadFields());
		Assert.Equal(header.Length, values.Length);
		Assert.Equal("v1-minmax", values[1]);
		Assert.Equal(original.Games[0].VisitsDelta7d!.Value.ToString(CultureInfo.InvariantCulture), values[10]);
		Assert.All(values.Skip(17), value => Assert.Equal(string.Empty, value));
		using var jsonExport = JsonDocument.Parse(ExportFileBuilder.Build(restored, "json").Content);
		Assert.Equal("v1-minmax", jsonExport.RootElement.GetProperty("algorithmVersion").GetString());
	}

	[Fact]
	public void ExportPreservesReviewedClassificationEvidenceAndCsvKeepsOnlyTheRelevantGame()
	{
		AnalysisSnapshotDto snapshot = Snapshot();
		var evidence = new ClassificationEvidenceDto("label_title_phrase", "title-phrases-v1", "tycoon",
			"Example Tycoon", s_nowUtc.AddDays(-1));
		var label = new ClassificationSuggestionDto(Guid.NewGuid(), "game", "1", "mechanic", "tycoon", "manual",
			"title-phrases-v1", "accepted", evidence, "Researcher", s_nowUtc, "Checked, with \"evidence\"",
			s_nowUtc, s_nowUtc.AddDays(1));
		ClassificationSuggestionDto link = label with { Id = Guid.NewGuid(), TargetKind = "external_entity",
			TargetId = Guid.NewGuid().ToString("D"), LabelType = "game_link", LabelValue = "1" };
		ClassificationSuggestionDto unrelated = label with { Id = Guid.NewGuid(), TargetId = "2" };
		snapshot = snapshot with { Explanation = snapshot.Explanation! with { Classifications = [label, link, unrelated] } };

		ExportFile csv = ExportFileBuilder.Build(snapshot, "csv");
		using var reader = new TextFieldParser(new MemoryStream(csv.Content), Encoding.UTF8) { TrimWhiteSpace = false };
		reader.SetDelimiters(",");
		string[] header = reader.ReadFields()!;
		string[] row = reader.ReadFields()!;
		Assert.Equal(header.Length, row.Length);
		string classificationJson = row[Array.IndexOf(header, "classificationsJson")];
		ClassificationSuggestionDto[] restored = JsonSerializer.Deserialize<ClassificationSuggestionDto[]>(classificationJson,
			new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
		Assert.Equal(new[] { label, link }, restored);
		using JsonDocument json = JsonDocument.Parse(ExportFileBuilder.Build(snapshot, "json").Content);
		Assert.Equal(3, json.RootElement.GetProperty("explanation").GetProperty("classifications").GetArrayLength());
		Assert.Equal("Researcher", json.RootElement.GetProperty("explanation").GetProperty("classifications")[0].GetProperty("reviewedBy").GetString());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void YouTubeEvidenceSurvivesJsonAndCsvDistinguishesUnknownFromZero(bool hasActivity)
	{
		AnalysisSnapshotDto snapshot = Snapshot();
		var indicators = new YouTubeIndicatorsDto("tracked_accepted_linked_youtube_videos", s_nowUtc.AddDays(-7),
			s_nowUtc, s_nowUtc.AddDays(-14), 1, hasActivity ? 1 : 0, hasActivity ? 0m : null,
			2, 1, 2, -1, [], hasActivity ? [] : ["baseline_views_missing"]);
		snapshot = snapshot with
		{
			Explanation = snapshot.Explanation! with
			{
				Games = [new GameScoreExplanationDto(snapshot.Games[0].UniverseId, new Dictionary<string, decimal?>(),
					new Dictionary<string, IReadOnlyList<string>>(), [], YouTubeIndicators: indicators)]
			}
		};
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(ExportFileBuilder.Build(snapshot, "json").Content, options)!;
		Assert.Equal(indicators.ActivityViewsPerDay, restored.Explanation!.Games[0].YouTubeIndicators!.ActivityViewsPerDay);
		Assert.Equal(indicators.Limitations, restored.Explanation.Games[0].YouTubeIndicators!.Limitations);
		using var reader = new TextFieldParser(new MemoryStream(ExportFileBuilder.Build(snapshot, "csv").Content), Encoding.UTF8);
		reader.SetDelimiters(",");
		string[] header = reader.ReadFields()!;
		string[] row = reader.ReadFields()!;
		Assert.Equal(header.Length, row.Length);
		Assert.Equal("classificationsJson", header[30]);
		Assert.Equal(hasActivity ? "0" : string.Empty, row[Array.IndexOf(header, "youtubeActivityViewsPerDay")]);
		Assert.Equal("-1", row[Array.IndexOf(header, "youtubeCreatorBreadthGrowth7d")]);
		YouTubeIndicatorsDto csvEvidence = JsonSerializer.Deserialize<YouTubeIndicatorsDto>(row[Array.IndexOf(header, "youtubeIndicatorsJson")], options)!;
		Assert.Equal(indicators.CompleteViewPairCount, csvEvidence.CompleteViewPairCount);
		Assert.Equal(indicators.Scope, csvEvidence.Scope);
		Assert.Equal(indicators.Limitations, csvEvidence.Limitations);
	}

	[Theory]
	[InlineData("-12.3456789012345678901234567", true)]
	[InlineData("0", false)]
	[InlineData(null, false)]
	public void AccelerationJsonAndCsvPreserveSignedRawValuesActualWindowsAndFullProvenance(string? rawValue, bool approximate)
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		AnalysisSnapshotDto original = TemporalSnapshot(false);
		GameScoreExplanationDto game = original.Explanation!.Games[0];
		GameTemporalEvidenceDto temporal = game.TemporalEvidence!;
		decimal? change = rawValue is null ? null : decimal.Parse(rawValue, CultureInfo.InvariantCulture);
		DateTime previousAt = temporal.VisitsBaseline!.ObservedAtUtc.AddDays(-7).AddSeconds(approximate ? -600 : 0);
		ObservationDto previous = temporal.VisitsBaseline! with
		{
			Value = 0m, ObservedAtUtc = previousAt, WindowStartUtc = previousAt, WindowEndUtc = previousAt,
			Provenance = "=official, \"previous endpoint\"\r\nverified", AdapterVersion = "acceleration-test-adapter"
		};
		var acceleration = new VisitsAccelerationEvidenceDto(rawValue is null ? null : previous,
			rawValue is null ? null : (temporal.VisitsBaseline!.ObservedAtUtc - previousAt).Ticks / (decimal)TimeSpan.TicksPerSecond,
			rawValue is null ? null : approximate ? -600m : 0m,
			rawValue is null ? null : temporal.VisitsVelocityPerDay - change, change,
			rawValue is null ? null : approximate, rawValue is null ? ["previous_baseline_missing"] : []);
		AnalysisTemporalPolicyDto policy = original.Explanation!.TemporalPolicy! with
		{
			AccelerationWindowSeconds = 14 * 86400,
			AccelerationUnit = "count_per_day_difference",
			AccelerationBaselineSelection = "nearest_observed_to_current_minus_14d_ties_earlier",
			PreviousIntervalMaximumDeviationSeconds = 1800
		};
		AnalysisSnapshotDto snapshot = original with
		{
			AlgorithmVersion = "acceleration-export-fixture",
			Explanation = original.Explanation! with
			{
				Games = [game with { TemporalEvidence = temporal with { Acceleration = acceleration } }], TemporalPolicy = policy
			}
		};

		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(ExportFileBuilder.Build(snapshot, "json").Content, options)!;
		GameTemporalEvidenceDto restoredTemporal = restored.Explanation!.Games[0].TemporalEvidence!;
		Assert.Equal(policy, restored.Explanation.TemporalPolicy);
		Assert.Equal(temporal.VisitsCurrent, restoredTemporal.VisitsCurrent);
		Assert.Equal(temporal.VisitsBaseline, restoredTemporal.VisitsBaseline);
		Verify(restoredTemporal.Acceleration!);
		using var reader = new TextFieldParser(new MemoryStream(ExportFileBuilder.Build(snapshot, "csv").Content), Encoding.UTF8)
		{
			TrimWhiteSpace = false
		};
		reader.SetDelimiters(",");
		string[] header = reader.ReadFields()!;
		string[] row = reader.ReadFields()!;
		Assert.Equal(63, header.Length);
		Assert.Equal(header.Length, row.Length);
		Assert.Equal("youtubeIndicatorsJson", header[37]);
		Assert.Equal("visitsPreviousBaselineAtUtc", header[38]);
		Assert.Equal("accelerationWindowSeconds", header[45]);
		Assert.Equal("1209600", Value("accelerationWindowSeconds"));
		Assert.Equal("count_per_day_difference", Value("accelerationUnit"));
		Assert.Equal("nearest_observed_to_current_minus_14d_ties_earlier", Value("accelerationBaselineSelection"));
		Assert.Equal("1800", Value("previousIntervalMaximumDeviationSeconds"));
		Assert.Equal(rawValue ?? string.Empty, Value("visitsVelocityChangePerDay"));
		Assert.Equal(acceleration.PreviousBaseline?.ObservedAtUtc.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
			Value("visitsPreviousBaselineAtUtc"));
		Assert.Equal(acceleration.PreviousElapsedSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
			Value("visitsPreviousElapsedSeconds"));
		Assert.Equal(acceleration.PreviousBaselineOffsetSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
			Value("visitsPreviousBaselineOffsetSeconds"));
		Assert.Equal(acceleration.PreviousVelocityPerDay?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
			Value("visitsPreviousVelocityPerDay"));
		Assert.Equal(acceleration.IsApproximateWindow?.ToString().ToLowerInvariant() ?? string.Empty, Value("visitsAccelerationWindowApproximate"));
		Verify(JsonSerializer.Deserialize<VisitsAccelerationEvidenceDto>(Value("accelerationEvidenceJson"), options)!);
		GameTemporalEvidenceDto csvTemporal = JsonSerializer.Deserialize<GameTemporalEvidenceDto>(Value("temporalEvidenceJson"), options)!;
		Assert.Equal(temporal.VisitsCurrent, csvTemporal.VisitsCurrent);
		Assert.Equal(temporal.VisitsBaseline, csvTemporal.VisitsBaseline);
		Verify(csvTemporal.Acceleration!);
		Assert.True(reader.EndOfData);

		string Value(string name) => row[Array.IndexOf(header, name)];
		void Verify(VisitsAccelerationEvidenceDto actual)
		{
			Assert.Equal(acceleration.PreviousBaseline, actual.PreviousBaseline);
			Assert.Equal(acceleration.PreviousElapsedSeconds, actual.PreviousElapsedSeconds);
			Assert.Equal(acceleration.PreviousBaselineOffsetSeconds, actual.PreviousBaselineOffsetSeconds);
			Assert.Equal(acceleration.PreviousVelocityPerDay, actual.PreviousVelocityPerDay);
			Assert.Equal(acceleration.VelocityChangePerDay, actual.VelocityChangePerDay);
			Assert.Equal(acceleration.IsApproximateWindow, actual.IsApproximateWindow);
			Assert.Equal(acceleration.Limitations, actual.Limitations);
		}
	}

	[Fact]
	public void HistoricalTemporalSnapshotWithoutAccelerationRemainsExportableWithBlankNewColumns()
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		AnalysisSnapshotDto original = TemporalSnapshot(true);
		JsonObject historical = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(original, options));
		Assert.IsType<JsonObject>(historical["explanation"]!["games"]![0]!["temporalEvidence"]).Remove("acceleration");
		JsonObject oldPolicy = Assert.IsType<JsonObject>(historical["explanation"]!["temporalPolicy"]);
		foreach (string field in new[] { "accelerationWindowSeconds", "accelerationUnit", "accelerationBaselineSelection", "previousIntervalMaximumDeviationSeconds" })
		{
			oldPolicy.Remove(field);
		}
		AnalysisSnapshotDto restored = historical.Deserialize<AnalysisSnapshotDto>(options)!;
		Assert.Null(restored.Explanation!.Games[0].TemporalEvidence!.Acceleration);
		Assert.Null(restored.Explanation.TemporalPolicy!.AccelerationWindowSeconds);
		Assert.Null(restored.Explanation.TemporalPolicy.AccelerationUnit);
		Assert.Null(restored.Explanation.TemporalPolicy.AccelerationBaselineSelection);
		Assert.Null(restored.Explanation.TemporalPolicy.PreviousIntervalMaximumDeviationSeconds);
		using var reader = new TextFieldParser(new MemoryStream(ExportFileBuilder.Build(restored, "csv").Content), Encoding.UTF8);
		reader.SetDelimiters(",");
		string[] header = reader.ReadFields()!;
		string[] row = reader.ReadFields()!;
		Assert.Equal(63, header.Length);
		Assert.Equal(header.Length, row.Length);
		Assert.Equal("v2-windowed-minmax", row[1]);
		Assert.Equal(original.Explanation!.Games[0].TemporalEvidence!.VisitsCurrent!.ObservedAtUtc.ToString("O", CultureInfo.InvariantCulture),
			row[Array.IndexOf(header, "visitsCurrentAtUtc")]);
		Assert.All(row.Skip(38), value => Assert.Equal(string.Empty, value));
		using JsonDocument json = JsonDocument.Parse(ExportFileBuilder.Build(restored, "json").Content);
		Assert.Equal("v2-windowed-minmax", json.RootElement.GetProperty("algorithmVersion").GetString());
		Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("explanation").GetProperty("games")[0]
			.GetProperty("temporalEvidence").GetProperty("acceleration").ValueKind);
	}

	[Theory]
	[InlineData("-10")]
	[InlineData("0")]
	[InlineData(null)]
	public void SearchEvidenceJsonAndCsvPreserveSignedDeltaManualProvenancePointsAndPolicy(string? rawDelta)
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		decimal? delta = rawDelta is null ? null : decimal.Parse(rawDelta, CultureInfo.InvariantCulture);
		DateTime windowEnd = s_nowUtc.Date;
		decimal previousMean = delta == 0m ? 50m : 60m;
		GoogleTrendsImportPointDto[] points = Enumerable.Range(0, 30).Select(day =>
		{
			DateTime start = windowEnd.AddDays(day - 30);
			decimal value = day < 23 ? previousMean : 50m;
			return rawDelta is null && day == 29
				? new GoogleTrendsImportPointDto(start, start.AddDays(1), 0m, "0", "low_volume_or_zero", false)
				: new GoogleTrendsImportPointDto(start, start.AddDays(1), value, value.ToString(CultureInfo.InvariantCulture), "index", false);
		}).ToArray();
		var context = new GoogleTrendsImportContextDto(windowEnd.AddDays(-30), windowEnd, "", "UTC", "web", 0, true);
		var series = new GoogleTrendsImportSeriesDto(1, "Fruit Tycoon, \"manual\"", 1, "search_term", "Fruit Tycoon", s_nowUtc.AddDays(-1), points);
		var evidence = new GoogleTrendsSearchEvidenceDto("google_trends", Guid.NewGuid(), new string('a', 64), new string('b', 64),
			"https://trends.google.com/trends/explore?q=Fruit%20Tycoon", "manual_reported", "google_trends_web_relative_interest_v1",
			"=Fixture, \"Reviewer\"", s_nowUtc.AddHours(-1), context, series, s_nowUtc, windowEnd, windowEnd.AddDays(-7),
			windowEnd.AddDays(-14), rawDelta is null ? 6 : 7, 7, rawDelta is null ? null : 50m, previousMean, delta,
			rawDelta is null ? ["search_current_window_incomplete"] : []);
		var policy = new GoogleTrendsSearchPolicyDto(7, 172800,
			"last_complete_utc_bucket_end_of_selected_import_no_value_fallback", "arithmetic_mean_7_complete_daily_indices",
			"current_7d_mean_minus_previous_7d_mean", "zero_below_one_missing_or_partial_is_unknown_per_window_no_imputation",
			"one_explicit_import_id_no_automatic_selection_or_cross_batch_mixing");
		AnalysisSnapshotDto baseline = Snapshot();
		AnalysisSnapshotDto snapshot = baseline with
		{
			AlgorithmVersion = "search-export-fixture",
			Explanation = baseline.Explanation! with
			{
				SearchPolicy = policy,
				Games = [new GameScoreExplanationDto(1, new Dictionary<string, decimal?>(), new Dictionary<string, IReadOnlyList<string>>(), [], SearchIndicators: evidence)]
			}
		};
		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(ExportFileBuilder.Build(snapshot, "json").Content, options)!;
		Assert.Equal(policy, restored.Explanation!.SearchPolicy);
		Verify(restored.Explanation.Games[0].SearchIndicators!);
		(string[] header, string[] row) = ReadCsv(snapshot);
		Assert.Equal(63, header.Length);
		Assert.Equal(header.Length, row.Length);
		Assert.Equal("previousIntervalMaximumDeviationSeconds", header[48]);
		Assert.Equal("searchImportId", header[49]);
		Assert.Equal("searchPolicyJson", header[60]);
		Assert.Equal(evidence.ImportId!.Value.ToString("D"), Value("searchImportId"));
		Assert.Equal(evidence.ContextHash, Value("searchContextHash"));
		Assert.Equal(windowEnd.ToString("O", CultureInfo.InvariantCulture), Value("searchWindowEndUtc"));
		Assert.Equal(windowEnd.AddDays(-7).ToString("O", CultureInfo.InvariantCulture), Value("searchCurrentWindowStartUtc"));
		Assert.Equal(windowEnd.AddDays(-14).ToString("O", CultureInfo.InvariantCulture), Value("searchPreviousWindowStartUtc"));
		Assert.Equal(rawDelta is null ? string.Empty : "50", Value("searchInterestMean7d"));
		Assert.Equal(previousMean.ToString(CultureInfo.InvariantCulture), Value("searchPreviousMean7d"));
		Assert.Equal(rawDelta ?? string.Empty, Value("searchDelta"));
		Assert.Equal(rawDelta is null ? "6" : "7", Value("searchCurrentUsablePointCount"));
		Assert.Equal("7", Value("searchPreviousUsablePointCount"));
		Verify(JsonSerializer.Deserialize<GoogleTrendsSearchEvidenceDto>(Value("searchEvidenceJson"), options)!);
		Assert.Equal(policy, JsonSerializer.Deserialize<GoogleTrendsSearchPolicyDto>(Value("searchPolicyJson"), options));
		AnalysisSnapshotDto withoutSearch = snapshot with { Explanation = snapshot.Explanation! with { SearchPolicy = null, Games = [] } };
		(string[] oldHeader, string[] oldRow) = ReadCsv(withoutSearch);
		Assert.Equal(oldHeader.Take(49).ToArray(), header.Take(49).ToArray());
		Assert.Equal(oldRow.Take(49).ToArray(), row.Take(49).ToArray());

		string Value(string name) => row[Array.IndexOf(header, name)];
		void Verify(GoogleTrendsSearchEvidenceDto actual)
		{
			Assert.Equal(evidence.SourceId, actual.SourceId);
			Assert.Equal(evidence.ImportId, actual.ImportId);
			Assert.Equal(evidence.ContextHash, actual.ContextHash);
			Assert.Equal(evidence.RawCsvSha256, actual.RawCsvSha256);
			Assert.Equal(evidence.SourceUrl, actual.SourceUrl);
			Assert.Equal(evidence.DataQuality, actual.DataQuality);
			Assert.Equal(evidence.MetricDefinition, actual.MetricDefinition);
			Assert.Equal(evidence.ImportedBy, actual.ImportedBy);
			Assert.Equal(evidence.ExportedAtUtc, actual.ExportedAtUtc);
			Assert.Equal(evidence.ComparisonAtUtc, actual.ComparisonAtUtc);
			Assert.Equal(evidence.Context, actual.Context);
			Assert.Equal(evidence.Series!.Header, actual.Series!.Header);
			Assert.Equal(evidence.Series.QueryKind, actual.Series.QueryKind);
			Assert.Equal(evidence.Series.Query, actual.Series.Query);
			Assert.Equal(evidence.Series.UniverseId, actual.Series.UniverseId);
			Assert.Equal(evidence.Series.GamePersistedAtUtc, actual.Series.GamePersistedAtUtc);
			Assert.Equal(evidence.Series.Points.ToArray(), actual.Series.Points.ToArray());
			Assert.Equal(evidence.InterestMean7d, actual.InterestMean7d);
			Assert.Equal(evidence.PreviousMean7d, actual.PreviousMean7d);
			Assert.Equal(evidence.Delta, actual.Delta);
			Assert.Equal(evidence.Limitations, actual.Limitations);
		}
	}

	[Fact]
	public void HistoricalSnapshotWithoutSearchFieldsRemainsExportableWithTwelveBlankSearchColumns()
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		AnalysisSnapshotDto original = TemporalSnapshot(true);
		JsonObject historical = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(original, options));
		Assert.IsType<JsonObject>(historical["explanation"]).Remove("searchPolicy");
		Assert.IsType<JsonObject>(historical["explanation"]!["games"]![0]).Remove("searchIndicators");
		AnalysisSnapshotDto restored = historical.Deserialize<AnalysisSnapshotDto>(options)!;
		Assert.Null(restored.Explanation!.SearchPolicy);
		Assert.Null(restored.Explanation.Games[0].SearchIndicators);
		(string[] header, string[] row) = ReadCsv(restored);
		Assert.Equal(63, header.Length);
		Assert.Equal(header.Length, row.Length);
		Assert.Equal("v2-windowed-minmax", row[1]);
		Assert.All(row.Skip(49), value => Assert.Equal(string.Empty, value));
		AnalysisSnapshotDto json = JsonSerializer.Deserialize<AnalysisSnapshotDto>(ExportFileBuilder.Build(restored, "json").Content, options)!;
		Assert.Equal("v2-windowed-minmax", json.AlgorithmVersion);
		Assert.Null(json.Explanation!.Games[0].SearchIndicators);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("0")]
	[InlineData("0.234567890123456789")]
	public void ExternalInterestJsonAndCsvPreserveNullableScorePolicyAndExistingColumns(string? rawScore)
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		decimal? score = rawScore is null ? null : decimal.Parse(rawScore, CultureInfo.InvariantCulture);
		var policy = new ExternalInterestPolicyDto(0.50m, 0.50m,
			"0.50 * norm(youtube_activity) + 0.50 * norm(search_interest)",
			"any_missing_component_is_null_no_weight_redistribution",
			"saved_sample_only_no_source_independence_claim");
		AnalysisSnapshotDto original = TemporalSnapshot(true);
		GameScoreExplanationDto originalGame = original.Explanation!.Games[0];
		var components = new Dictionary<string, decimal?>(originalGame.NormalizedComponents)
		{
			["external_interest_score"] = score,
			["youtube_activity"] = 0.1m,
			["search_interest"] = rawScore is null ? null : 0.369135780246913578m
		};
		AnalysisSnapshotDto snapshot = original with
		{
			AlgorithmVersion = "external-interest-export-fixture",
			Explanation = original.Explanation with
			{
				ExternalInterestPolicy = policy,
				Games = [originalGame with { NormalizedComponents = components }]
			}
		};
		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(ExportFileBuilder.Build(snapshot, "json").Content, options)!;
		Assert.Equal(policy, restored.Explanation!.ExternalInterestPolicy);
		Assert.Equal(score, restored.Explanation.Games[0].NormalizedComponents["external_interest_score"]);
		Assert.Equal(0.1m, restored.Explanation.Games[0].NormalizedComponents["youtube_activity"]);
		Assert.Equal(components["search_interest"], restored.Explanation.Games[0].NormalizedComponents["search_interest"]);

		CultureInfo previousCulture = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
			(string[] header, string[] row) = ReadCsv(snapshot);
			Assert.Equal(63, header.Length);
			Assert.Equal(header.Length, row.Length);
			Assert.Equal("searchPolicyJson", header[60]);
			Assert.Equal("externalInterestScore", header[61]);
			Assert.Equal("externalInterestPolicyJson", header[62]);
			Assert.Equal(rawScore ?? string.Empty, row[61]);
			Assert.Equal(policy, JsonSerializer.Deserialize<ExternalInterestPolicyDto>(row[62], options));
			AnalysisSnapshotDto withoutPolicy = snapshot with { Explanation = snapshot.Explanation! with { ExternalInterestPolicy = null } };
			(string[] previousHeader, string[] previousRow) = ReadCsv(withoutPolicy);
			Assert.Equal(previousHeader.Take(61).ToArray(), header.Take(61).ToArray());
			Assert.Equal(previousRow.Take(61).ToArray(), row.Take(61).ToArray());
			Assert.All(previousRow.Skip(61), value => Assert.Equal(string.Empty, value));
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}

	[Fact]
	public void HistoricalSnapshotWithoutExternalInterestPolicyKeepsStoredComponentsAndExportsBlankNewCells()
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		AnalysisSnapshotDto original = TemporalSnapshot(true);
		GameScoreExplanationDto game = original.Explanation!.Games[0];
		original = original with
		{
			Explanation = original.Explanation with
			{
				Games = [game with { NormalizedComponents = new Dictionary<string, decimal?> { ["external_interest_score"] = 0.875m } }]
			}
		};
		JsonObject historical = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(original, options));
		Assert.IsType<JsonObject>(historical["explanation"]).Remove("externalInterestPolicy");
		AnalysisSnapshotDto restored = historical.Deserialize<AnalysisSnapshotDto>(options)!;
		Assert.Null(restored.Explanation!.ExternalInterestPolicy);
		Assert.Equal(0.875m, restored.Explanation.Games[0].NormalizedComponents["external_interest_score"]);
		(string[] header, string[] row) = ReadCsv(restored);
		Assert.Equal(63, header.Length);
		Assert.Equal(header.Length, row.Length);
		Assert.Equal("v2-windowed-minmax", row[1]);
		Assert.All(row.Skip(61), value => Assert.Equal(string.Empty, value));
		AnalysisSnapshotDto json = JsonSerializer.Deserialize<AnalysisSnapshotDto>(ExportFileBuilder.Build(restored, "json").Content, options)!;
		Assert.Null(json.Explanation!.ExternalInterestPolicy);
		Assert.Equal(0.875m, json.Explanation.Games[0].NormalizedComponents["external_interest_score"]);
	}

	private static (string[] Header, string[] Row) ReadCsv(AnalysisSnapshotDto snapshot)
	{
		using var reader = new TextFieldParser(new MemoryStream(ExportFileBuilder.Build(snapshot, "csv").Content), Encoding.UTF8) { TrimWhiteSpace = false };
		reader.SetDelimiters(",");
		string[] header = reader.ReadFields()!;
		string[] row = reader.ReadFields()!;
		Assert.True(reader.EndOfData);
		return (header, row);
	}

	[Theory]
	[InlineData("xlsx")]
	[InlineData("JSON")]
	[InlineData("")]
	public void UnsupportedFormatsAreRejected(string format)
	{
		Assert.Throws<ArgumentException>(() => ExportFileBuilder.Build(Snapshot(), format));
	}

	[Fact]
	public void MultipartExportSizeIsBounded()
	{
		AnalysisSnapshotDto snapshot = Snapshot();
		snapshot = snapshot with { Games = [snapshot.Games[0] with { Name = new string('x', 4 * 1024 * 1024) }] };

		JobExecutionException exception = Assert.Throws<JobExecutionException>(() => ExportFileBuilder.Build(snapshot, "json"));

		Assert.Equal("export_too_large", exception.Code);
		Assert.False(exception.Retryable);
	}

	[Fact]
	public async Task GeneratedIdIsPersistedWithAFenceBeforeMultipartUploadAsync()
	{
		using var fixture = new Fixture();
		fixture.Http.ResponseFactory = async (request, cancellationToken) =>
		{
			Assert.Equal("https", request.RequestUri!.Scheme);
			Assert.Equal("www.googleapis.com", request.RequestUri.Host);
			Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
			Assert.Equal("test-access-token", request.Headers.Authorization.Parameter);
			if (request.Method == HttpMethod.Get)
			{
				Assert.Equal("/drive/v3/files/generateIds", request.RequestUri.AbsolutePath);
				Assert.Contains("count=1", request.RequestUri.Query);
				return Reply("{\"ids\":[\"file_123\"]}");
			}
			Assert.NotNull(fixture.Queue.CheckpointJson);
			using var checkpoint = JsonDocument.Parse(fixture.Queue.CheckpointJson);
			Assert.Equal("file_123", checkpoint.RootElement.GetProperty("fileId").GetString());
			Assert.Equal(fixture.Lease.LeaseToken, fixture.Queue.RenewedToken);
			Assert.Equal("multipart/related", request.Content!.Headers.ContentType!.MediaType);
			string body = await request.Content.ReadAsStringAsync(cancellationToken);
			Assert.Contains("\"id\":\"file_123\"", body);
			Assert.Contains("\"parents\":[\"folder_123\"]", body);
			Assert.Contains("\"snapshotId\"", body);
			Assert.DoesNotContain("test-access-token", body);
			return Reply("{\"id\":\"file_123\"}");
		};

		bool completed = await fixture.Handler.ExecuteAsync(fixture.Lease, CancellationToken.None);

		Assert.True(completed);
		Assert.Equal(2, fixture.Http.Requests);
		Assert.Equal(1, fixture.Completion.Calls);
		Assert.Equal("https://drive.google.com/file/d/file_123/view", fixture.Completion.FileUrl);
		Assert.Equal(fixture.Snapshot.SnapshotId, fixture.Completion.ReportId);
	}

	[Fact]
	public async Task RetryReusesThePersistedIdAndResolvesConflictThroughMetadataAsync()
	{
		using var fixture = new Fixture();
		JobLease lease = fixture.Lease with { CheckpointJson = "{\"fileId\":\"file_123\"}", AttemptCount = 2 };
		fixture.Http.ResponseFactory = (request, _) =>
		{
			Assert.DoesNotContain("generateIds", request.RequestUri!.AbsolutePath);
			if (request.Method == HttpMethod.Post)
			{
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict));
			}
			Assert.Equal("/drive/v3/files/file_123", request.RequestUri.AbsolutePath);
			return Task.FromResult(Reply("{\"id\":\"file_123\",\"trashed\":false}"));
		};

		bool completed = await fixture.Handler.ExecuteAsync(lease, CancellationToken.None);

		Assert.True(completed);
		Assert.Equal(2, fixture.Http.Requests);
		Assert.Equal("https://drive.google.com/file/d/file_123/view", fixture.Completion.FileUrl);
	}

	[Fact]
	public async Task AFailedUploadCanBeRetriedWithoutGeneratingAnotherIdAsync()
	{
		using var fixture = new Fixture();
		fixture.Http.ResponseFactory = (request, _) => Task.FromResult(request.Method == HttpMethod.Get
			? Reply("{\"ids\":[\"file_123\"]}") : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

		JobExecutionException failure = await Assert.ThrowsAsync<JobExecutionException>(() => fixture.Handler.ExecuteAsync(fixture.Lease, CancellationToken.None));
		Assert.True(failure.Retryable);
		string checkpoint = Assert.IsType<string>(fixture.Queue.CheckpointJson);
		fixture.Http.ResponseFactory = (request, _) =>
		{
			Assert.Equal(HttpMethod.Post, request.Method);
			return Task.FromResult(Reply("{\"id\":\"file_123\"}"));
		};

		bool completed = await fixture.Handler.ExecuteAsync(fixture.Lease with { CheckpointJson = checkpoint }, CancellationToken.None);

		Assert.True(completed);
		Assert.Equal(3, fixture.Http.Requests);
	}

	[Fact]
	public async Task LostLeaseBeforeCheckpointPreventsUploadAsync()
	{
		using var fixture = new Fixture();
		fixture.Queue.RenewResult = false;

		bool completed = await fixture.Handler.ExecuteAsync(fixture.Lease, CancellationToken.None);

		Assert.False(completed);
		Assert.Equal(1, fixture.Http.Requests);
		Assert.Equal(0, fixture.Completion.Calls);
	}

	[Fact]
	public async Task LostLeaseAfterUploadDoesNotReportACommittedCompletionAsync()
	{
		using var fixture = new Fixture();
		fixture.Completion.Result = false;

		bool completed = await fixture.Handler.ExecuteAsync(fixture.Lease, CancellationToken.None);

		Assert.False(completed);
		Assert.NotNull(fixture.Queue.CheckpointJson);
		Assert.Equal(1, fixture.Completion.Calls);
	}

	[Fact]
	public async Task AnExpiredReportDoesNotGenerateOrUploadAFileAsync()
	{
		using var fixture = new Fixture();
		fixture.Snapshots.Result = null;

		JobExecutionException failure = await Assert.ThrowsAsync<JobExecutionException>(() => fixture.Handler.ExecuteAsync(fixture.Lease, CancellationToken.None));

		Assert.Equal("report_expired_or_not_found", failure.Code);
		Assert.False(failure.Retryable);
		Assert.Equal(0, fixture.Http.Requests);
	}

	[Theory]
	[InlineData("null")]
	[InlineData("{}")]
	[InlineData("{\"fileId\":\"../other\"}")]
	public async Task InvalidCheckpointIsNotReplacedWithANewExternalFileAsync(string checkpoint)
	{
		using var fixture = new Fixture();

		JobExecutionException failure = await Assert.ThrowsAsync<JobExecutionException>(() =>
			fixture.Handler.ExecuteAsync(fixture.Lease with { CheckpointJson = checkpoint }, CancellationToken.None));

		Assert.Equal("invalid_export_checkpoint", failure.Code);
		Assert.Equal(0, fixture.Http.Requests);
	}

	[Theory]
	[InlineData(HttpStatusCode.Unauthorized, "google_drive_unauthorized", false)]
	[InlineData(HttpStatusCode.Forbidden, "google_drive_forbidden", false)]
	[InlineData(HttpStatusCode.TooManyRequests, "google_drive_rate_limited", true)]
	[InlineData(HttpStatusCode.ServiceUnavailable, "google_drive_unavailable", true)]
	public async Task ProviderErrorsExposeOnlySafeCodesAndTheCorrectRetryClassAsync(HttpStatusCode status, string expectedCode, bool retryable)
	{
		using var fixture = new Fixture();
		fixture.Http.ResponseFactory = (_, _) => Task.FromResult(new HttpResponseMessage(status)
		{
			Content = new StringContent("secret-provider-response")
		});

		JobExecutionException failure = await Assert.ThrowsAsync<JobExecutionException>(() => fixture.Handler.ExecuteAsync(fixture.Lease, CancellationToken.None));

		Assert.Equal(expectedCode, failure.Code);
		Assert.Equal(retryable, failure.Retryable);
		Assert.DoesNotContain("secret", failure.Message);
		Assert.DoesNotContain("test-access-token", failure.Message);
		Assert.Equal(0, fixture.Completion.Calls);
	}

	[Fact]
	public async Task TimeoutIsRetryableAndRetainsCheckpointStateAsync()
	{
		using var fixture = new Fixture();
		fixture.Http.ResponseFactory = (_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException());

		JobExecutionException failure = await Assert.ThrowsAsync<JobExecutionException>(() =>
			fixture.Handler.ExecuteAsync(fixture.Lease with { CheckpointJson = "{\"fileId\":\"file_123\"}" }, CancellationToken.None));

		Assert.Equal("google_drive_timeout", failure.Code);
		Assert.True(failure.Retryable);
		Assert.NotNull(fixture.Queue.CheckpointJson);
	}

	[Fact]
	public async Task CallerCancellationPropagatesAsync()
	{
		using var fixture = new Fixture();
		using var cancellation = new CancellationTokenSource();
		fixture.Http.ResponseFactory = (_, token) =>
		{
			cancellation.Cancel();
			return Task.FromCanceled<HttpResponseMessage>(token);
		};

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Handler.ExecuteAsync(fixture.Lease, cancellation.Token));
	}

	[Fact]
	public async Task MissingCredentialsRejectCreationBeforeAnyDatabaseOrQueueOperationAsync()
	{
		var options = new DbContextOptionsBuilder<TrendsDbContext>().UseNpgsql("Host=localhost;Database=not_used;Username=not_used").Options;
		await using var db = new TrendsDbContext(options, new FixedClock());
		var queue = new FakeQueue();
		var jobs = new PostgresExportJobs(db, queue, Options.Create(new GoogleDriveOptions()), new FixedClock());

		var result = await jobs.CreateGoogleDriveAsync(Guid.NewGuid(), "json", CancellationToken.None);

		Assert.Equal(BackendResultKind.Unavailable, result.Kind);
		Assert.Equal("google_drive_credentials_not_configured", result.ErrorCode);
		Assert.Equal(0, queue.EnqueueCalls);
	}

	private static AnalysisSnapshotDto Snapshot() => new(Guid.NewGuid(), "test-v1", s_nowUtc, s_nowUtc.AddDays(-7), s_nowUtc,
		[new GameListItemDto(1, "Example", "Developer", null, null, -12.3456789012345678901234567m, 0,
			null, 0.25m, null, "insufficient_history", "low")],
		new AnalysisExplanationDto("within-scale", ["metricKey"], ["limited history"], []));

	private static AnalysisSnapshotDto TemporalSnapshot(bool approximate)
	{
		AnalysisSnapshotDto snapshot = Snapshot();
		DateTime currentAtUtc = s_nowUtc.AddMinutes(-4);
		DateTime baselineAtUtc = currentAtUtc.AddDays(-7).AddSeconds(approximate ? 600 : 0);
		decimal elapsedSeconds = (decimal)(currentAtUtc - baselineAtUtc).TotalSeconds;
		var current = new ObservationDto("roblox", "1", "game", "visits", 2000m, "count", currentAtUtc, currentAtUtc,
			currentAtUtc, s_nowUtc, null, null, "observed", "=source, \"official\"\r\nverified", "test-adapter-v2");
		var baseline = current with { Value = 1000m, WindowStartUtc = baselineAtUtc, WindowEndUtc = baselineAtUtc, ObservedAtUtc = baselineAtUtc };
		var ccu = current with { MetricKey = "ccu", Value = 0m };
		var evidence = new GameTemporalEvidenceDto(s_nowUtc, ccu, current, baseline, elapsedSeconds,
			approximate ? 600m : 0m, 1000m * 86400m / elapsedSeconds, approximate);
		return snapshot with
		{
			AlgorithmVersion = "v2-windowed-minmax",
			Games = [snapshot.Games[0] with { VisitsDelta7d = 1000m }],
			Explanation = snapshot.Explanation! with
			{
				Games = [new GameScoreExplanationDto(1, new Dictionary<string, decimal?>(), new Dictionary<string, IReadOnlyList<string>>(), [], evidence)],
				TemporalPolicy = new AnalysisTemporalPolicyDto(900, 900, 604800, "nearest; ties earlier", "visits/day")
			}
		};
	}

	private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK)
	{
		Content = new StringContent(json, Encoding.UTF8, "application/json")
	};

	private sealed class Fixture : IDisposable
	{
		private readonly HttpClient _client;

		public Fixture()
		{
			Snapshot = GoogleDriveExportTests.Snapshot();
			Snapshots.Result = Snapshot;
			_client = new HttpClient(Http);
			var client = new GoogleDriveClient(_client, Options.Create(new GoogleDriveOptions
			{
				AccessToken = "test-access-token", FolderId = "folder_123"
			}));
			Handler = new GoogleDriveExportHandler(Snapshots, Queue, Completion, client, new FixedClock());
			Lease = new JobLease(Guid.NewGuid(), "export",
				JsonSerializer.Serialize(new DriveExportPayload(Snapshot.SnapshotId, "json"), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
				"google_drive", Guid.NewGuid(), s_nowUtc.AddMinutes(2), 1, null);
		}

		public AnalysisSnapshotDto Snapshot { get; }
		public FakeSnapshots Snapshots { get; } = new();
		public FakeQueue Queue { get; } = new();
		public FakeCompletion Completion { get; } = new();
		public FakeHttp Http { get; } = new();
		public GoogleDriveExportHandler Handler { get; }
		public JobLease Lease { get; }
		public void Dispose() => _client.Dispose();
	}

	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(s_nowUtc);
	}

	private sealed class FakeHttp : HttpMessageHandler
	{
		public int Requests { get; private set; }
		public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> ResponseFactory { get; set; } = (request, _) =>
			Task.FromResult(request.Method == HttpMethod.Get ? Reply("{\"ids\":[\"file_123\"]}") : Reply("{\"id\":\"file_123\"}"));

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests++;
			return ResponseFactory(request, cancellationToken);
		}
	}

	private sealed class FakeSnapshots : ISnapshotStore
	{
		public AnalysisSnapshotDto? Result { get; set; }
		public Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken) => Task.FromResult(Result);
		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto snapshot,
			DateTime inputsExpireAtUtc, string inputsJson, CancellationToken cancellationToken) => throw new NotSupportedException();
	}

	private sealed class FakeCompletion : IExportCompletionStore
	{
		public bool Result { get; set; } = true;
		public int Calls { get; private set; }
		public string? FileUrl { get; private set; }
		public Guid ReportId { get; private set; }
		public Task<bool> CompleteAsync(JobLease lease, Guid reportId, string fileUrl, CancellationToken cancellationToken)
		{
			Calls++;
			FileUrl = fileUrl;
			ReportId = reportId;
			return Task.FromResult(Result);
		}
	}

	private sealed class FakeQueue : IJobQueue
	{
		public string? CheckpointJson { get; private set; }
		public Guid RenewedToken { get; private set; }
		public bool RenewResult { get; set; } = true;
		public int EnqueueCalls { get; private set; }
		public Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson, CancellationToken cancellationToken)
		{
			CheckpointJson = checkpointJson;
			RenewedToken = leaseToken;
			return Task.FromResult(RenewResult);
		}
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken)
		{
			EnqueueCalls++;
			throw new NotSupportedException();
		}
		public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable, TimeSpan retryDelay, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
