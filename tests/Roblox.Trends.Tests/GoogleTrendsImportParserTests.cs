using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Roblox.Trends.Adapters.GoogleTrends;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GoogleTrendsImportParserTests
{
	private static readonly DateTime s_now = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);
	private readonly GoogleTrendsCsvParser _parser = new();

	[Fact]
	public void CompleteDailyImportPreservesRawValuesAndDistinctMissingSemantics()
	{
		GoogleTrendsImportRequestDto request = Request(values: ["100", "1", "0", "<1", "", "001"]);
		ParsedGoogleTrendsImport parsed = Success(request);
		GoogleTrendsImportSeriesDto series = Assert.Single(parsed.Series);
		Assert.Null(series.GamePersistedAtUtc);
		Assert.Equal(30, series.Points.Count);
		Assert.Equal(100m, series.Points[0].IndexValue);
		Assert.Equal("index", series.Points[0].ValueKind);
		Assert.Equal(0m, series.Points[2].IndexValue);
		Assert.Equal("low_volume_or_zero", series.Points[2].ValueKind);
		Assert.Null(series.Points[3].IndexValue);
		Assert.Equal("below_one", series.Points[3].ValueKind);
		Assert.Null(series.Points[4].IndexValue);
		Assert.Equal("missing", series.Points[4].ValueKind);
		Assert.Equal("001", series.Points[5].RawValue);
		Assert.Equal(1m, series.Points[5].IndexValue);
		Assert.All(series.Points, point => Assert.False(point.IsPartial));
		Assert.Equal(request.Context.RangeStartUtc, series.Points[0].WindowStartUtc);
		Assert.Equal(request.Context.RangeEndUtc, series.Points[^1].WindowEndUtc);
	}

	[Fact]
	public void BomBlankLinesPreambleAndQuotedCommaOrEscapedQuoteHeadersAreSupported()
	{
		const string header = "Game, \"example\" 世界";
		GoogleTrendsImportRequestDto request = Request(headers: [header]);
		request = request with { CsvText = "\uFEFF\r\nCategory: All categories\r\n\r\n" + request.CsvText.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n\r\n" };
		ParsedGoogleTrendsImport parsed = Success(request);
		Assert.Equal(header, Assert.Single(parsed.Series).Header);
		Assert.Equal(30, parsed.Series[0].Points.Count);
	}

	[Fact]
	public void QuotedDatesAndValuesFollowRfc4180WithoutFormulaEvaluation()
	{
		GoogleTrendsImportRequestDto request = Request(values: ["50"]);
		request = request with { CsvText = request.CsvText.Replace(",50", ",\"50\"", StringComparison.Ordinal)
			.Replace(request.Context.RangeStartUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
				"\"" + request.Context.RangeStartUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "\"", StringComparison.Ordinal) };
		Assert.Equal("50", Success(request).Series[0].Points[0].RawValue);
	}

	[Theory]
	[InlineData("=1+1")]
	[InlineData("+10")]
	[InlineData("-1")]
	[InlineData("1.5")]
	[InlineData("1,5")]
	[InlineData("101")]
	[InlineData("<2")]
	[InlineData("00")]
	[InlineData(" 1")]
	[InlineData("1 ")]
	[InlineData("1e2")]
	[InlineData("NaN")]
	[InlineData("999999999999999999999999")]
	public void UnsupportedNumericTokensAreRejected(string token)
	{
		AssertInvalid(Request(values: [token]), "google_trends_csv_value_invalid");
	}

	[Fact]
	public void MissingValuesDoNotPreventImportOrBecomeZero()
	{
		ParsedGoogleTrendsImport parsed = Success(Request(values: [""]));
		Assert.All(parsed.Series[0].Points, point =>
		{
			Assert.Null(point.IndexValue);
			Assert.Equal("missing", point.ValueKind);
			Assert.Equal("", point.RawValue);
		});
	}

	[Fact]
	public void FinalPartialBucketIsExplicitAndOnlyFinalPointIsMarked()
	{
		GoogleTrendsImportRequestDto request = Request(end: s_now.Date.AddDays(1));
		request = request with { LastBucketIsPartial = true };
		ParsedGoogleTrendsImport parsed = Success(request);
		Assert.Single(parsed.Series[0].Points, point => point.IsPartial);
		Assert.True(parsed.Series[0].Points[^1].IsPartial);
		Assert.Equal(s_now.Date, parsed.Series[0].Points[^1].WindowStartUtc);
	}

	[Fact]
	public void PartialBucketMayStartExactlyAtExportTime()
	{
		GoogleTrendsImportRequestDto request = Request(end: s_now.Date.AddDays(1));
		request = request with { LastBucketIsPartial = true, ExportedAtUtc = s_now.Date };
		Assert.True(Success(request).Series[0].Points[^1].IsPartial);
	}

	[Theory]
	[InlineData("unknown", "google_trends_partial_attestation_required")]
	[InlineData("future_whole", "google_trends_bucket_export_time_invalid")]
	[InlineData("partial_already_ended", "google_trends_bucket_export_time_invalid")]
	[InlineData("partial_not_started", "google_trends_bucket_export_time_invalid")]
	public void PartialAttestationAndExportBoundaryAreValidated(string mode, string code)
	{
		GoogleTrendsImportRequestDto request = Request();
		request = mode switch
		{
			"unknown" => request with { LastBucketIsPartial = null },
			"future_whole" => request with { ExportedAtUtc = request.Context.RangeEndUtc.AddTicks(-1) },
			"partial_already_ended" => request with { LastBucketIsPartial = true, ExportedAtUtc = request.Context.RangeEndUtc },
			_ => request with { LastBucketIsPartial = true, ExportedAtUtc = request.Context.RangeEndUtc.AddDays(-1).AddTicks(-1) }
		};
		AssertInvalid(request, code);
	}

	[Theory]
	[InlineData(30, 1)]
	[InlineData(45, 8)]
	public void SupportedRangeAndColumnLimitsAreInclusive(int days, int columns)
	{
		string[] headers = Enumerable.Range(1, columns).Select(index => $"Game{index}").ToArray();
		ParsedGoogleTrendsImport parsed = Success(Request(days: days, headers: headers));
		Assert.Equal(days * columns, parsed.Series.Sum(series => series.Points.Count));
	}

	[Theory]
	[InlineData("days29")]
	[InlineData("days46")]
	[InlineData("non_midnight")]
	[InlineData("non_utc")]
	[InlineData("reversed")]
	[InlineData("timezone")]
	[InlineData("search_property")]
	[InlineData("category")]
	[InlineData("unconfirmed")]
	[InlineData("lower_region")]
	[InlineData("region_control")]
	[InlineData("region_null")]
	[InlineData("region_long")]
	[InlineData("region_separator")]
	public void UnsupportedContextIsRejected(string mode)
	{
		GoogleTrendsImportRequestDto request = Request();
		GoogleTrendsImportContextDto context = request.Context;
		context = mode switch
		{
			"days29" => context with { RangeStartUtc = context.RangeEndUtc.AddDays(-29) },
			"days46" => context with { RangeStartUtc = context.RangeEndUtc.AddDays(-46) },
			"non_midnight" => context with { RangeStartUtc = context.RangeStartUtc.AddHours(1) },
			"non_utc" => context with { RangeStartUtc = DateTime.SpecifyKind(context.RangeStartUtc, DateTimeKind.Unspecified) },
			"reversed" => context with { RangeStartUtc = context.RangeEndUtc },
			"timezone" => context with { TimeZone = "Europe/London" },
			"search_property" => context with { SearchProperty = "youtube" },
			"category" => context with { CategoryId = 1 },
			"unconfirmed" => context with { ComparisonConfirmed = false },
			"lower_region" => context with { Region = "us" },
			"region_control" => context with { Region = "US\n" },
			"region_null" => context with { Region = null! },
			"region_long" => context with { Region = new string('A', 17) },
			_ => context with { Region = "US--CA" }
		};
		AssertInvalid(request with { Context = context }, "google_trends_context_invalid");
	}

	[Theory]
	[InlineData("")]
	[InlineData("US")]
	[InlineData("US-CA")]
	[InlineData("GB-ENG")]
	[InlineData("001")]
	public void CanonicalGeoScopeIsPreserved(string region)
	{
		GoogleTrendsImportRequestDto request = Request();
		Assert.Equal(region, Success(request with { Context = request.Context with { Region = region } }).Context.Region);
	}

	[Theory]
	[InlineData("http://trends.google.com/trends/explore")]
	[InlineData("https://trends.google.com.evil.invalid/trends/explore")]
	[InlineData("https://user:password@trends.google.com/trends/explore")]
	[InlineData("https://trends.google.com:444/trends/explore")]
	[InlineData("https://trends.google.com/trends/explore/other")]
	[InlineData("https://trends.google.com/other")]
	[InlineData("https://trends.google.com/trends/explore\n")]
	[InlineData(" https://trends.google.com/trends/explore")]
	[InlineData("javascript:alert(1)")]
	public void UnsupportedSourceUrlsAreRejectedWithoutFetching(string url)
	{
		AssertInvalid(Request() with { SourceUrl = url }, "google_trends_source_url_invalid");
	}

	[Fact]
	public void ExploreTrailingSlashAndQueryAreAcceptedAsProvenance()
	{
		Success(Request() with { SourceUrl = "https://trends.google.com/trends/explore/?geo=US&q=Game%20One" });
	}

	[Theory]
	[InlineData("id", "google_trends_import_request_invalid")]
	[InlineData("importer_blank", "google_trends_importer_invalid")]
	[InlineData("importer_long", "google_trends_importer_invalid")]
	[InlineData("importer_control", "google_trends_importer_invalid")]
	[InlineData("importer_untrimmed", "google_trends_importer_invalid")]
	[InlineData("export_future", "google_trends_export_time_invalid")]
	[InlineData("export_non_utc", "google_trends_export_time_invalid")]
	[InlineData("url_long", "google_trends_source_url_invalid")]
	public void ImportIdentityAndProvenanceAreValidated(string mode, string code)
	{
		GoogleTrendsImportRequestDto request = Request();
		request = mode switch
		{
			"id" => request with { ImportId = Guid.Empty },
			"importer_blank" => request with { ImportedBy = " " },
			"importer_long" => request with { ImportedBy = new string('a', 129) },
			"importer_control" => request with { ImportedBy = "agent\tname" },
			"importer_untrimmed" => request with { ImportedBy = " agent " },
			"export_future" => request with { ExportedAtUtc = s_now.AddTicks(1) },
			"export_non_utc" => request with { ExportedAtUtc = DateTime.SpecifyKind(s_now, DateTimeKind.Unspecified) },
			_ => request with { SourceUrl = "https://trends.google.com/trends/explore?q=" + new string('x', 2048) }
		};
		AssertInvalid(request, code);
	}

	[Theory]
	[InlineData("null_request")]
	[InlineData("null_context")]
	[InlineData("null_csv")]
	[InlineData("null_importer")]
	[InlineData("null_url")]
	[InlineData("null_series")]
	[InlineData("null_series_entry")]
	public void NullRuntimePayloadsReturnInvalidRatherThanThrow(string mode)
	{
		GoogleTrendsImportRequestDto request = Request();
		request = mode switch
		{
			"null_request" => null!,
			"null_context" => request with { Context = null! },
			"null_csv" => request with { CsvText = null! },
			"null_importer" => request with { ImportedBy = null! },
			"null_url" => request with { SourceUrl = null! },
			"null_series" => request with { Series = null! },
			_ => request with { Series = [null!] }
		};
		Assert.Equal(BackendResultKind.Invalid, _parser.Parse(request, s_now).Kind);
	}

	[Theory]
	[InlineData("empty")]
	[InlineData("too_many")]
	[InlineData("index_zero")]
	[InlineData("duplicate_index")]
	[InlineData("duplicate_game")]
	[InlineData("invalid_game")]
	[InlineData("query_kind")]
	[InlineData("query_blank")]
	[InlineData("query_control")]
	[InlineData("query_long")]
	[InlineData("header_long")]
	[InlineData("header_control")]
	public void InvalidSeriesMappingsAreRejected(string mode)
	{
		GoogleTrendsImportRequestDto request = Request(headers: ["One", "Two"]);
		GoogleTrendsImportSeriesRequestDto first = request.Series[0];
		GoogleTrendsImportSeriesRequestDto[] series = mode switch
		{
			"empty" => [],
			"too_many" => Enumerable.Range(1, 9).Select(index => first with { ColumnIndex = index, UniverseId = index }).ToArray(),
			"index_zero" => [first with { ColumnIndex = 0 }, request.Series[1]],
			"duplicate_index" => [first, request.Series[1] with { ColumnIndex = 1 }],
			"duplicate_game" => [first, request.Series[1] with { UniverseId = first.UniverseId }],
			"invalid_game" => [first with { UniverseId = 0 }, request.Series[1]],
			"query_kind" => [first with { QueryKind = "auto" }, request.Series[1]],
			"query_blank" => [first with { Query = " " }, request.Series[1]],
			"query_control" => [first with { Query = "x\nvalue" }, request.Series[1]],
			"query_long" => [first with { Query = new string('x', 257) }, request.Series[1]],
			"header_long" => [first with { Header = new string('x', 513) }, request.Series[1]],
			_ => [first with { Header = "One\r\nTwo" }, request.Series[1]]
		};
		AssertInvalid(request with { Series = series }, "google_trends_series_mapping_invalid");
	}

	[Fact]
	public void EveryCsvColumnMustHaveExactOrdinalHeaderMapping()
	{
		GoogleTrendsImportRequestDto request = Request(headers: ["One", "Two"]);
		AssertInvalid(request with { Series = [request.Series[0]] }, "google_trends_csv_header_invalid");
		AssertInvalid(request with { Series = [request.Series[0] with { Header = "one" }, request.Series[1]] }, "google_trends_csv_header_invalid");
	}

	[Fact]
	public void TopicQueryIsPreservedWithoutTreatingItsIdAsSearchTerm()
	{
		GoogleTrendsImportRequestDto request = Request();
		request = request with { Series = [request.Series[0] with { QueryKind = "topic", Query = "/m/0k1ht" }] };
		Assert.Equal("topic", Success(request).Series[0].QueryKind);
		Assert.Equal("/m/0k1ht", Success(request).Series[0].Query);
	}

	[Theory]
	[InlineData("wrong_day")]
	[InlineData("duplicate_date")]
	[InlineData("missing_date")]
	[InlineData("extra_date")]
	[InlineData("reversed")]
	[InlineData("non_iso")]
	[InlineData("extra_column")]
	public void CsvGridMustBeDailyContiguousAndExactlyMatchDeclaredRange(string mode)
	{
		GoogleTrendsImportRequestDto request = Request();
		string[] lines = request.CsvText.Split('\n');
		request = mode switch
		{
			"wrong_day" => request with { CsvText = request.CsvText.Replace(lines[1][..10], request.Context.RangeStartUtc.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal) },
			"duplicate_date" => request with { CsvText = request.CsvText.Replace(lines[2][..10], lines[1][..10], StringComparison.Ordinal) },
			"missing_date" => request with { CsvText = string.Join('\n', lines.Where((_, index) => index != 2)) },
			"extra_date" => request with { CsvText = request.CsvText + "\n" + request.Context.RangeEndUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ",50" },
			"reversed" => request with { CsvText = lines[0] + "\n" + string.Join('\n', lines.Skip(1).Reverse()) },
			"non_iso" => request with { CsvText = request.CsvText.Replace(lines[1][..10], "09/18/2026", StringComparison.Ordinal) },
			_ => request with { CsvText = request.CsvText.Replace(lines[1], lines[1] + ",50", StringComparison.Ordinal) }
		};
		AssertInvalid(request, "google_trends_csv_grid_invalid");
	}

	[Theory]
	[InlineData("Week,Game")]
	[InlineData("Jour,Game")]
	[InlineData("Category: Arts & Entertainment\nDay,Game")]
	[InlineData("Category: All categories\nCategory: All categories\nDay,Game")]
	public void UnsupportedHeadersAndPreamblesAreRejected(string prefix)
	{
		GoogleTrendsImportRequestDto request = Request();
		AssertInvalid(request with { CsvText = prefix + request.CsvText[request.CsvText.IndexOf('\n')..] }, "google_trends_csv_header_invalid");
	}

	[Theory]
	[InlineData("Day,\"Game")]
	[InlineData("Day,Ga\"me")]
	[InlineData("Day,\"Game\"suffix")]
	[InlineData("Day,\"Ga\"me\"")]
	public void MalformedQuotesReturnInvalidWithoutThrowing(string header)
	{
		GoogleTrendsImportRequestDto request = Request();
		AssertInvalid(request with { CsvText = header + request.CsvText[request.CsvText.IndexOf('\n')..] }, "google_trends_csv_malformed");
	}

	[Fact]
	public void QuotedEmbeddedNewlineIsParsedAsOneCellThenRejectedAsUnsupportedHeader()
	{
		GoogleTrendsImportRequestDto request = Request();
		AssertInvalid(request with { CsvText = "Day,\"Game\nName\"" + request.CsvText[request.CsvText.IndexOf('\n')..] }, "google_trends_csv_header_invalid");
	}

	[Fact]
	public void CsvLimitIsUtf8BytesRatherThanCharacterCountAndRejectsMalformedUnicode()
	{
		AssertInvalid(Request() with { CsvText = new string('x', 65537) }, "google_trends_csv_size_invalid");
		AssertInvalid(Request() with { CsvText = new string('界', 22000) }, "google_trends_csv_size_invalid");
		AssertInvalid(Request() with { CsvText = "Day,Game\n\ud800" }, "google_trends_csv_encoding_invalid");
	}

	[Fact]
	public void CsvByteLimitIsInclusive()
	{
		GoogleTrendsImportRequestDto request = Request();
		request = request with { CsvText = request.CsvText + new string('\n', 65536 - Encoding.UTF8.GetByteCount(request.CsvText)) };
		Assert.Equal(65536, Encoding.UTF8.GetByteCount(request.CsvText));
		Success(request);
	}

	[Fact]
	public void FileHashUsesExactUtf8IncludingBomAndNewlines()
	{
		GoogleTrendsImportRequestDto request = Request();
		ParsedGoogleTrendsImport first = Success(request);
		Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(request.CsvText))), first.RawCsvSha256);
		ParsedGoogleTrendsImport bom = Success(request with { CsvText = "\uFEFF" + request.CsvText });
		Assert.NotEqual(first.RawCsvSha256, bom.RawCsvSha256);
		Assert.NotEqual(first.ContextHash, bom.ContextHash);
		Assert.Equal(64, first.PayloadHash.Length);
	}

	[Fact]
	public void SeriesRequestOrderAndImportIdDoNotChangeCanonicalHashes()
	{
		GoogleTrendsImportRequestDto request = Request(headers: ["One", "Two"]);
		ParsedGoogleTrendsImport first = Success(request);
		ParsedGoogleTrendsImport reversed = Success(request with { ImportId = Guid.NewGuid(), Series = request.Series.Reverse().ToArray() });
		Assert.Equal(first.PayloadHash, reversed.PayloadHash);
		Assert.Equal(first.ContextHash, reversed.ContextHash);
		Assert.Equal(1, reversed.Series[0].ColumnIndex);
	}

	[Theory]
	[InlineData("game")]
	[InlineData("importer")]
	[InlineData("url")]
	public void ContextHashExcludesBindingAndImporterWhilePayloadHashDetectsThem(string changed)
	{
		GoogleTrendsImportRequestDto request = Request();
		GoogleTrendsImportRequestDto alternate = changed switch
		{
			"game" => request with { Series = [request.Series[0] with { UniverseId = 100 }] },
			"importer" => request with { ImportedBy = "another-reviewer" },
			_ => request with { SourceUrl = "https://trends.google.com/trends/explore/?q=Game" }
		};
		ParsedGoogleTrendsImport original = Success(request);
		ParsedGoogleTrendsImport other = Success(alternate);
		Assert.Equal(original.ContextHash, other.ContextHash);
		Assert.NotEqual(original.PayloadHash, other.PayloadHash);
	}

	[Theory]
	[InlineData("query")]
	[InlineData("query_kind")]
	[InlineData("region")]
	[InlineData("export_time")]
	public void ContextHashSeparatesScaleContextQueryAndExportTime(string changed)
	{
		GoogleTrendsImportRequestDto request = Request();
		GoogleTrendsImportRequestDto alternate = changed switch
		{
			"query" => request with { Series = [request.Series[0] with { Query = "another query" }] },
			"query_kind" => request with { Series = [request.Series[0] with { QueryKind = "topic" }] },
			"region" => request with { Context = request.Context with { Region = "US" } },
			_ => request with { ExportedAtUtc = request.ExportedAtUtc.AddTicks(-1) }
		};
		Assert.NotEqual(Success(request).ContextHash, Success(alternate).ContextHash);
		Assert.NotEqual(Success(request).PayloadHash, Success(alternate).PayloadHash);
	}

	private ParsedGoogleTrendsImport Success(GoogleTrendsImportRequestDto request)
	{
		BackendResult<ParsedGoogleTrendsImport> result = _parser.Parse(request, s_now);
		Assert.True(result.Kind == BackendResultKind.Success, result.ErrorCode);
		return result.Value!;
	}

	private void AssertInvalid(GoogleTrendsImportRequestDto request, string code)
	{
		BackendResult<ParsedGoogleTrendsImport> result = _parser.Parse(request, s_now);
		Assert.Equal(BackendResultKind.Invalid, result.Kind);
		Assert.Equal(code, result.ErrorCode);
		Assert.Null(result.Value);
	}

	private static GoogleTrendsImportRequestDto Request(int days = 30, string[]? headers = null, string[]? values = null, DateTime? end = null)
	{
		headers ??= ["Game"];
		values ??= ["50"];
		DateTime rangeEnd = end ?? s_now.Date;
		DateTime rangeStart = rangeEnd.AddDays(-days);
		string csv = "Day," + string.Join(',', headers.Select(Escape)) + "\n" + string.Join('\n', Enumerable.Range(0, days).Select(day =>
			rangeStart.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "," +
			string.Join(',', headers.Select(_ => Escape(values[day % values.Length])))));
		GoogleTrendsImportSeriesRequestDto[] series = headers.Select((header, index) =>
			new GoogleTrendsImportSeriesRequestDto(index + 1, header, index + 1, "search_term", header)).ToArray();
		return new GoogleTrendsImportRequestDto(Guid.NewGuid(), csv, "https://trends.google.com/trends/explore?q=Game", s_now,
			"reviewer", false, new GoogleTrendsImportContextDto(rangeStart, rangeEnd, "", "UTC", "web", 0, true), series);
	}

	private static string Escape(string value) => value.IndexOfAny([',', '"', '\r', '\n']) >= 0
		? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}
