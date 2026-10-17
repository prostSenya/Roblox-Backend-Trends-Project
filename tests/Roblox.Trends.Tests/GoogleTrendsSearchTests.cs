using System.Text.Json;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GoogleTrendsSearchTests
{
	private static readonly DateTime s_anchor = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);
	private static readonly Guid s_importId = Guid.Parse("98127445-dad4-4822-8981-100000000001");
	private static readonly DateTime s_gamePersisted = s_anchor.AddDays(-20);

	[Fact]
	public void MeansAndDeltaUseLastFourteenCompleteDaysFromOneExplicitImport()
	{
		GoogleTrendsSearchEvidenceDto result = Build(Input());
		Assert.Equal(50m, result.InterestMean7d);
		Assert.Equal(30m, result.PreviousMean7d);
		Assert.Equal(20m, result.Delta);
		Assert.Equal(7, result.CurrentUsablePointCount);
		Assert.Equal(7, result.PreviousUsablePointCount);
		Assert.Equal(s_anchor.Date, result.WindowEndUtc);
		Assert.Equal(s_anchor.Date.AddDays(-7), result.CurrentWindowStartUtc);
		Assert.Equal(s_anchor.Date.AddDays(-14), result.PreviousWindowStartUtc);
		Assert.Equal(s_importId, result.ImportId);
		Assert.Equal("manual_reported", result.DataQuality);
		Assert.Equal("reviewer", result.ImportedBy);
		Assert.Equal("google_trends_web_relative_interest_v1", result.MetricDefinition);
		Assert.Equal(30, result.Series!.Points.Count);
		Assert.Equal(s_gamePersisted, result.Series.GamePersistedAtUtc);
		Assert.Contains("relative_index_not_absolute_search_volume", result.Limitations);
		Assert.Contains("manual_reported_import_not_independently_verified", result.Limitations);
	}

	[Fact]
	public void DeltaMayBeNegativeOrExactlyZero()
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		GoogleTrendsImportSeriesDto original = batch.Series[0];
		GoogleTrendsImportSeriesDto descending = original with { Points = original.Points.Select(point =>
			point.WindowStartUtc >= batch.Context.RangeEndUtc.AddDays(-7) ? Value(point, 10) : point).ToArray() };
		Assert.Equal(-20m, Build(input with { GoogleTrendsImport = batch with { Series = [descending] } }).Delta);
		GoogleTrendsImportSeriesDto constant = original with { Points = original.Points.Select(point => Value(point, 30)).ToArray() };
		GoogleTrendsSearchEvidenceDto flat = Build(input with { GoogleTrendsImport = batch with { Series = [constant] } });
		Assert.Equal(0m, flat.Delta);
		Assert.Equal(30m, flat.InterestMean7d);
	}

	[Fact]
	public void SevenPointMeanUsesDecimalWithoutIntegerRounding()
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		GoogleTrendsImportSeriesDto series = batch.Series[0] with { Points = batch.Series[0].Points.Select(point =>
			point.WindowEndUtc == batch.Context.RangeEndUtc ? Value(point, 51) : point).ToArray() };
		GoogleTrendsSearchEvidenceDto result = Build(input with { GoogleTrendsImport = batch with { Series = [series] } });
		Assert.Equal(351m / 7m, result.InterestMean7d);
		Assert.Equal(351m / 7m - 30m, result.Delta);
	}

	[Theory]
	[InlineData("low_volume_or_zero", "0")]
	[InlineData("below_one", "<1")]
	[InlineData("missing", "")]
	public void UnusableCurrentPointDoesNotFallBackToOlderGoodDays(string kind, string raw)
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		GoogleTrendsImportSeriesDto series = batch.Series[0] with { Points = batch.Series[0].Points.Select(point =>
			point.WindowEndUtc == batch.Context.RangeEndUtc ? point with { IndexValue = kind == "low_volume_or_zero" ? 0m : null,
				RawValue = raw, ValueKind = kind } : point).ToArray() };
		GoogleTrendsSearchEvidenceDto result = Build(input with { GoogleTrendsImport = batch with { Series = [series] } });
		Assert.Null(result.InterestMean7d);
		Assert.Null(result.Delta);
		Assert.Equal(30m, result.PreviousMean7d);
		Assert.Equal(6, result.CurrentUsablePointCount);
		Assert.Equal(batch.Context.RangeEndUtc, result.WindowEndUtc);
		Assert.Contains($"google_trends_current_{kind}", result.Limitations);
		Assert.Contains("google_trends_current_incomplete", result.Limitations);
	}

	[Theory]
	[InlineData("low_volume_or_zero", "0")]
	[InlineData("below_one", "<1")]
	[InlineData("missing", "")]
	public void PreviousWeekFailureDoesNotInvalidateCurrentInterest(string kind, string raw)
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		GoogleTrendsImportSeriesDto series = batch.Series[0] with { Points = batch.Series[0].Points.Select(point =>
			point.WindowEndUtc == batch.Context.RangeEndUtc.AddDays(-7) ? point with { IndexValue = kind == "low_volume_or_zero" ? 0m : null,
				RawValue = raw, ValueKind = kind } : point).ToArray() };
		GoogleTrendsSearchEvidenceDto result = Build(input with { GoogleTrendsImport = batch with { Series = [series] } });
		Assert.Equal(50m, result.InterestMean7d);
		Assert.Null(result.PreviousMean7d);
		Assert.Null(result.Delta);
		Assert.Equal(6, result.PreviousUsablePointCount);
		Assert.Equal(7, result.CurrentUsablePointCount);
	}

	[Fact]
	public void FinalPartialBucketIsExcludedFromCommonEndWithoutUsingItsValue()
	{
		GoogleTrendsImportDto batch = Batch(partial: true);
		GoogleTrendsImportSeriesDto series = batch.Series[0] with { Points = batch.Series[0].Points.Select(point =>
			point.IsPartial ? point with { ValueKind = "missing", RawValue = "", IndexValue = null } : point).ToArray() };
		GoogleTrendsSearchEvidenceDto result = Build(Input(batch with { Series = [series] }));
		Assert.Equal(s_anchor.Date, result.WindowEndUtc);
		Assert.Equal(50m, result.InterestMean7d);
		Assert.Equal(20m, result.Delta);
		Assert.True(result.Series!.Points[^1].IsPartial);
	}

	[Theory]
	[InlineData(0, true)]
	[InlineData(1, false)]
	public void CompleteWindowAgeHasInclusiveFortyEightHourBound(int extraTicks, bool available)
	{
		AnalysisInput input = Input();
		DateTime comparison = input.GoogleTrendsImport!.Context.RangeEndUtc.AddHours(48).AddTicks(extraTicks);
		input = input with { PeriodEndUtc = comparison, CapturedAtUtc = comparison };
		GoogleTrendsSearchEvidenceDto result = Build(input);
		Assert.Equal(available, result.InterestMean7d.HasValue);
		if (!available)
		{
			Assert.Contains("google_trends_window_stale", result.Limitations);
		}
	}

	[Fact]
	public void HistoricalComparisonUsesItsOwnAgeAndAllowsLaterCapture()
	{
		AnalysisInput input = Input();
		input = input with { CapturedAtUtc = s_anchor.AddDays(20), GoogleTrendsImport = input.GoogleTrendsImport! with { ExpiresAtUtc = s_anchor.AddDays(30) } };
		Assert.Equal(50m, Build(input).InterestMean7d);
	}

	[Fact]
	public void CompleteWindowAfterHistoricalComparisonIsNeverFutureEvidence()
	{
		AnalysisInput input = Input();
		input = input with { PeriodEndUtc = input.GoogleTrendsImport!.Context.RangeEndUtc.AddTicks(-1) };
		GoogleTrendsSearchEvidenceDto result = Build(input);
		Assert.Null(result.InterestMean7d);
		Assert.Contains("google_trends_window_future", result.Limitations);
	}

	[Theory]
	[InlineData("no_id", "google_trends_import_not_selected")]
	[InlineData("no_source", "google_trends_source_not_selected")]
	[InlineData("missing_batch", "google_trends_import_missing")]
	[InlineData("wrong_id", "google_trends_import_mismatch")]
	[InlineData("empty_id", "google_trends_import_mismatch")]
	public void ExplicitImportIsRequiredAndNoOtherBatchIsAutoselected(string mode, string reason)
	{
		AnalysisInput input = Input();
		input = mode switch
		{
			"no_id" => input with { Request = input.Request with { GoogleTrendsImportId = null } },
			"no_source" => input with { Request = input.Request with { SourceIds = ["roblox"] } },
			"missing_batch" => input with { GoogleTrendsImport = null },
			"wrong_id" => input with { Request = input.Request with { GoogleTrendsImportId = Guid.NewGuid() } },
			_ => input with { Request = input.Request with { GoogleTrendsImportId = Guid.Empty } }
		};
		GoogleTrendsSearchEvidenceDto result = Build(input);
		Assert.Null(result.InterestMean7d);
		Assert.Null(result.Delta);
		Assert.Contains(reason, result.Limitations);
		Assert.Null(result.Series);
	}

	[Theory]
	[InlineData("source")]
	[InlineData("quality")]
	[InlineData("metric")]
	[InlineData("context_hash")]
	[InlineData("csv_hash")]
	[InlineData("source_url")]
	[InlineData("importer")]
	[InlineData("persisted_future")]
	[InlineData("persisted_non_utc")]
	[InlineData("expired")]
	[InlineData("expiry_non_utc")]
	[InlineData("exported_future")]
	[InlineData("exported_non_utc")]
	public void BatchMetadataMustBeManualCompatibleLiveAndAsOfCapture(string mode)
	{
		GoogleTrendsImportDto batch = Batch();
		batch = mode switch
		{
			"source" => batch with { SourceId = "wordstat" },
			"quality" => batch with { DataQuality = "observed" },
			"metric" => batch with { MetricDefinition = "other" },
			"context_hash" => batch with { ContextHash = new string('x', 64) },
			"csv_hash" => batch with { RawCsvSha256 = "123" },
			"source_url" => batch with { SourceUrl = "https://example.com/trends/explore" },
			"importer" => batch with { ImportedBy = " " },
			"persisted_future" => batch with { PersistedAtUtc = s_anchor.AddTicks(1) },
			"persisted_non_utc" => batch with { PersistedAtUtc = DateTime.SpecifyKind(batch.PersistedAtUtc, DateTimeKind.Unspecified) },
			"expired" => batch with { ExpiresAtUtc = s_anchor },
			"expiry_non_utc" => batch with { ExpiresAtUtc = DateTime.SpecifyKind(batch.ExpiresAtUtc, DateTimeKind.Unspecified) },
			"exported_future" => batch with { ExportedAtUtc = s_anchor.AddTicks(1) },
			_ => batch with { ExportedAtUtc = DateTime.SpecifyKind(batch.ExportedAtUtc, DateTimeKind.Unspecified) }
		};
		GoogleTrendsSearchEvidenceDto result = Build(Input(batch));
		Assert.Null(result.InterestMean7d);
		Assert.Contains("google_trends_import_metadata_invalid", result.Limitations);
	}

	[Theory]
	[InlineData("timezone")]
	[InlineData("property")]
	[InlineData("category")]
	[InlineData("unconfirmed")]
	[InlineData("range")]
	[InlineData("non_midnight")]
	[InlineData("non_utc")]
	[InlineData("null")]
	public void CommonContextMustMatchSupportedDailyUtcDefinition(string mode)
	{
		GoogleTrendsImportDto batch = Batch();
		GoogleTrendsImportContextDto context = batch.Context;
		context = mode switch
		{
			"timezone" => context with { TimeZone = "America/New_York" },
			"property" => context with { SearchProperty = "youtube" },
			"category" => context with { CategoryId = 1 },
			"unconfirmed" => context with { ComparisonConfirmed = false },
			"range" => context with { RangeStartUtc = context.RangeEndUtc.AddDays(-29) },
			"non_midnight" => context with { RangeStartUtc = context.RangeStartUtc.AddTicks(1) },
			"non_utc" => context with { RangeStartUtc = DateTime.SpecifyKind(context.RangeStartUtc, DateTimeKind.Unspecified) },
			_ => null!
		};
		GoogleTrendsSearchEvidenceDto result = Build(Input(batch with { Context = context }));
		Assert.Null(result.InterestMean7d);
		Assert.Contains("google_trends_context_invalid", result.Limitations);
	}

	[Theory]
	[InlineData("global_request_regional_batch")]
	[InlineData("different_region")]
	[InlineData("multiple_regions")]
	[InlineData("language")]
	public void ScopeCannotBeSilentlyReinterpreted(string mode)
	{
		AnalysisInput input = Input();
		if (mode == "global_request_regional_batch")
		{
			input = input with { GoogleTrendsImport = input.GoogleTrendsImport! with { Context = input.GoogleTrendsImport!.Context with { Region = "US" } } };
		}
		else
		{
			input = input with { Request = input.Request with { Regions = mode == "multiple_regions" ? ["US", "GB"]
				: mode == "different_region" ? ["US"] : [], Languages = mode == "language" ? ["en"] : [] } };
		}
		Assert.Null(Build(input).InterestMean7d);
	}

	[Fact]
	public void ExactSingleRegionalScopeIsSupported()
	{
		AnalysisInput input = Input();
		input = input with { Request = input.Request with { Regions = ["US"] },
			GoogleTrendsImport = input.GoogleTrendsImport! with { Context = input.GoogleTrendsImport!.Context with { Region = "US" } } };
		Assert.Equal(50m, Build(input).InterestMean7d);
	}

	[Theory]
	[InlineData("missing_dictionary")]
	[InlineData("missing_game")]
	[InlineData("new_incarnation")]
	[InlineData("missing_binding")]
	[InlineData("non_utc_binding")]
	[InlineData("future_binding")]
	public void GameBindingRequiresMatchingActualPersistedIncarnation(string mode)
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		input = mode switch
		{
			"missing_dictionary" => input with { GamePersistedAtUtc = null },
			"missing_game" => input with { GamePersistedAtUtc = new Dictionary<long, DateTime>() },
			"new_incarnation" => input with { GamePersistedAtUtc = new Dictionary<long, DateTime> { [1] = s_gamePersisted.AddDays(1) } },
			"missing_binding" => input with { GoogleTrendsImport = batch with { Series = [batch.Series[0] with { GamePersistedAtUtc = null }] } },
			"non_utc_binding" => input with { GoogleTrendsImport = batch with { Series = [batch.Series[0] with { GamePersistedAtUtc = DateTime.SpecifyKind(s_gamePersisted, DateTimeKind.Unspecified) }] } },
			_ => input with { GamePersistedAtUtc = new Dictionary<long, DateTime> { [1] = s_anchor.AddTicks(1) },
				GoogleTrendsImport = batch with { Series = [batch.Series[0] with { GamePersistedAtUtc = s_anchor.AddTicks(1) }] } }
		};
		Assert.Contains("google_trends_game_incarnation_mismatch", Build(input).Limitations);
		Assert.Null(Build(input).InterestMean7d);
	}

	[Fact]
	public void UnmappedOrChangedGameDoesNotInvalidateOtherSelectedGames()
	{
		AnalysisInput input = Input(Batch(seriesCount: 2), gameCount: 3);
		input = input with { GamePersistedAtUtc = new Dictionary<long, DateTime> { [1] = s_gamePersisted, [2] = s_gamePersisted.AddDays(1), [3] = s_gamePersisted } };
		IReadOnlyDictionary<long, GoogleTrendsSearchEvidenceDto> result = GoogleTrendsSearchBuilder.Build(input);
		Assert.Equal(50m, result[1].InterestMean7d);
		Assert.Null(result[2].InterestMean7d);
		Assert.Null(result[3].InterestMean7d);
		Assert.Contains("google_trends_game_incarnation_mismatch", result[2].Limitations);
		Assert.Contains("google_trends_game_unmapped", result[3].Limitations);
	}

	[Fact]
	public void EightGameBatchIsBoundedAndUnselectedSeriesAreNotReturned()
	{
		IReadOnlyDictionary<long, GoogleTrendsSearchEvidenceDto> results = GoogleTrendsSearchBuilder.Build(Input(Batch(seriesCount: 8), gameCount: 8));
		Assert.Equal(8, results.Count);
		Assert.All(results.Values, value => Assert.Equal(50m, value.InterestMean7d));
		Assert.Single(GoogleTrendsSearchBuilder.Build(Input(Batch(seriesCount: 8), gameCount: 1)));
	}

	[Fact]
	public void DuplicateGameMappingsAreUnavailableOnlyForThatGame()
	{
		GoogleTrendsImportDto batch = Batch(seriesCount: 3);
		batch = batch with { Series = [batch.Series[0], batch.Series[1] with { UniverseId = 1 }, batch.Series[2]] };
		IReadOnlyDictionary<long, GoogleTrendsSearchEvidenceDto> results = GoogleTrendsSearchBuilder.Build(Input(batch, gameCount: 3));
		Assert.Null(results[1].InterestMean7d);
		Assert.Contains("google_trends_game_mapping_ambiguous", results[1].Limitations);
		Assert.Equal(50m, results[3].InterestMean7d);
	}

	[Theory]
	[InlineData("overlap")]
	[InlineData("missing_day")]
	[InlineData("non_utc")]
	[InlineData("not_daily")]
	[InlineData("partial_middle")]
	[InlineData("inconsistent_partial")]
	[InlineData("duplicate_column")]
	[InlineData("null_points")]
	public void AllSeriesMustShareOneCompleteDailyGrid(string mode)
	{
		GoogleTrendsImportDto batch = Batch(seriesCount: 2);
		GoogleTrendsImportSeriesDto bad = batch.Series[1];
		GoogleTrendsImportPointDto[] points = bad.Points.ToArray();
		if (mode == "overlap") points[1] = points[0];
		if (mode == "non_utc") points[1] = points[1] with { WindowStartUtc = DateTime.SpecifyKind(points[1].WindowStartUtc, DateTimeKind.Unspecified) };
		if (mode == "not_daily") points[1] = points[1] with { WindowEndUtc = points[1].WindowEndUtc.AddHours(-1) };
		if (mode == "partial_middle") points[1] = points[1] with { IsPartial = true };
		if (mode == "inconsistent_partial") points[^1] = points[^1] with { IsPartial = true };
		bad = bad with { Points = mode == "missing_day" ? points.Skip(1).ToArray() : mode == "null_points" ? null! : points,
			ColumnIndex = mode == "duplicate_column" ? 1 : bad.ColumnIndex };
		GoogleTrendsSearchEvidenceDto result = Build(Input(batch with { Series = [batch.Series[0], bad] }));
		Assert.Null(result.InterestMean7d);
		Assert.Contains("google_trends_series_grid_invalid", result.Limitations);
	}

	[Theory]
	[InlineData("value_raw_mismatch")]
	[InlineData("fractional")]
	[InlineData("negative")]
	[InlineData("over_100")]
	[InlineData("invalid_kind")]
	[InlineData("formula_raw")]
	[InlineData("null_raw")]
	public void RequiredIndexValuesNeedConsistentRawIntegerTokens(string mode)
	{
		AnalysisInput input = Input();
		GoogleTrendsImportDto batch = input.GoogleTrendsImport!;
		GoogleTrendsImportSeriesDto series = batch.Series[0];
		GoogleTrendsImportPointDto last = series.Points[^1];
		last = mode switch
		{
			"value_raw_mismatch" => last with { RawValue = "40" },
			"fractional" => last with { IndexValue = 50.1m, RawValue = "50.1" },
			"negative" => last with { IndexValue = -1m, RawValue = "-1" },
			"over_100" => last with { IndexValue = 101m, RawValue = "101" },
			"invalid_kind" => last with { ValueKind = "observed" },
			"formula_raw" => last with { RawValue = "=50" },
			_ => last with { RawValue = null! }
		};
		series = series with { Points = series.Points.Take(series.Points.Count - 1).Append(last).ToArray() };
		GoogleTrendsSearchEvidenceDto result = Build(input with { GoogleTrendsImport = batch with { Series = [series] } });
		Assert.Null(result.InterestMean7d);
		Assert.Equal(30m, result.PreviousMean7d);
		Assert.Contains("google_trends_current_value_invalid", result.Limitations);
	}

	[Fact]
	public void SeriesAndPointInputOrderingDoesNotChangeEvidence()
	{
		GoogleTrendsImportDto batch = Batch(seriesCount: 2);
		GoogleTrendsImportDto reverse = batch with { Series = batch.Series.Reverse().Select(series =>
			series with { Points = series.Points.Reverse().ToArray() }).ToArray() };
		Assert.Equal(JsonSerializer.Serialize(Build(Input(batch))), JsonSerializer.Serialize(Build(Input(reverse))));
	}

	[Fact]
	public void LegacyInputWithoutImportSelectionKeepsNullSearchIndicators()
	{
		AnalysisInput input = Input() with { GoogleTrendsImport = null, GamePersistedAtUtc = null };
		input = input with { Request = input.Request with { GoogleTrendsImportId = null } };
		GoogleTrendsSearchEvidenceDto result = Build(input);
		Assert.Null(result.ImportId);
		Assert.Null(result.InterestMean7d);
		Assert.Null(result.PreviousMean7d);
		Assert.Null(result.Delta);
	}

	[Fact]
	public void EvidenceJsonPreservesFullManualProvenanceAndWindowValues()
	{
		GoogleTrendsSearchEvidenceDto evidence = Build(Input());
		GoogleTrendsSearchEvidenceDto restored = JsonSerializer.Deserialize<GoogleTrendsSearchEvidenceDto>(JsonSerializer.Serialize(evidence))!;
		Assert.Equal(evidence.ContextHash, restored.ContextHash);
		Assert.Equal(evidence.RawCsvSha256, restored.RawCsvSha256);
		Assert.Equal(evidence.SourceUrl, restored.SourceUrl);
		Assert.Equal(evidence.ExportedAtUtc, restored.ExportedAtUtc);
		Assert.Equal(evidence.InterestMean7d, restored.InterestMean7d);
		Assert.Equal(evidence.WindowEndUtc, restored.WindowEndUtc);
		Assert.Equal(evidence.Series!.Query, restored.Series!.Query);
		Assert.Equal(evidence.Series.Points.Count, restored.Series.Points.Count);
	}

	private static GoogleTrendsSearchEvidenceDto Build(AnalysisInput input) => GoogleTrendsSearchBuilder.Build(input)[1];

	private static GoogleTrendsImportPointDto Value(GoogleTrendsImportPointDto point, int value) => point with
		{ IndexValue = value, RawValue = value.ToString(System.Globalization.CultureInfo.InvariantCulture), ValueKind = "index" };

	private static AnalysisInput Input(GoogleTrendsImportDto? batch = null, int gameCount = 1)
	{
		batch ??= Batch();
		return new AnalysisInput(new AnalysisJobRequestDto("7d", ["roblox", "google_trends"], [], [], new AnalysisFilterDto([], null, null), "normal", batch.Id),
			s_anchor, s_anchor.AddDays(-7), s_anchor, s_anchor.AddDays(5), Enumerable.Range(1, gameCount).Select(index =>
				new GameListItemDto(index, $"Game {index}", "Developer", null, null, null, null, null, null, null, "unknown", "low")).ToArray(),
			[], GoogleTrendsImport: batch, GamePersistedAtUtc: Enumerable.Range(1, gameCount).ToDictionary(index => (long)index, _ => s_gamePersisted));
	}

	private static GoogleTrendsImportDto Batch(int seriesCount = 1, bool partial = false)
	{
		DateTime end = partial ? s_anchor.Date.AddDays(1) : s_anchor.Date;
		DateTime completeEnd = partial ? end.AddDays(-1) : end;
		DateTime start = end.AddDays(-30);
		GoogleTrendsImportSeriesDto[] series = Enumerable.Range(1, seriesCount).Select(index => new GoogleTrendsImportSeriesDto(index,
			$"Game {index}", index, "search_term", $"Game {index}", s_gamePersisted, Enumerable.Range(0, 30).Select(day =>
			{
				DateTime date = start.AddDays(day);
				int value = date >= completeEnd.AddDays(-7) ? 50 : date >= completeEnd.AddDays(-14) ? 30 : 20;
				return new GoogleTrendsImportPointDto(date, date.AddDays(1), value, value.ToString(System.Globalization.CultureInfo.InvariantCulture),
					"index", partial && day == 29);
			}).ToArray())).ToArray();
		return new GoogleTrendsImportDto(s_importId, "google_trends", "manual_reported", "google_trends_web_relative_interest_v1",
			new string('a', 64), new string('b', 64), "https://trends.google.com/trends/explore?q=Game", s_anchor.AddHours(-2), "reviewer",
			new GoogleTrendsImportContextDto(start, end, "", "UTC", "web", 0, true), series, s_anchor.AddHours(-1), s_anchor.AddDays(5));
	}
}
