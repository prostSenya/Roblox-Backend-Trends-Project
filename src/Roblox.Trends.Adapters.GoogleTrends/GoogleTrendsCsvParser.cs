using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Adapters.GoogleTrends;

public sealed class GoogleTrendsCsvParser : IGoogleTrendsCsvParser
{
	public const string MetricDefinition = "google_trends_web_relative_interest_v1";
	public const int MaximumCsvBytes = 65536;
	private static readonly UTF8Encoding s_utf8 = new(false, true);

	public BackendResult<ParsedGoogleTrendsImport> Parse(GoogleTrendsImportRequestDto request, DateTime nowUtc)
	{
		if (request is null || request.ImportId == Guid.Empty || nowUtc.Kind != DateTimeKind.Utc)
		{
			return Invalid("google_trends_import_request_invalid");
		}
		if (!ValidText(request.ImportedBy, 128) || request.ImportedBy != request.ImportedBy.Trim())
		{
			return Invalid("google_trends_importer_invalid");
		}
		if (!ValidSourceUrl(request.SourceUrl))
		{
			return Invalid("google_trends_source_url_invalid");
		}
		if (request.ExportedAtUtc.Kind != DateTimeKind.Utc || request.ExportedAtUtc > nowUtc)
		{
			return Invalid("google_trends_export_time_invalid");
		}
		GoogleTrendsImportContextDto? context = request.Context;
		if (context is null || context.RangeStartUtc.Kind != DateTimeKind.Utc || context.RangeEndUtc.Kind != DateTimeKind.Utc
			|| context.RangeStartUtc.TimeOfDay != TimeSpan.Zero || context.RangeEndUtc.TimeOfDay != TimeSpan.Zero
			|| context.RangeEndUtc <= context.RangeStartUtc || (context.RangeEndUtc - context.RangeStartUtc).Days is < 30 or > 45
			|| context.TimeZone != "UTC" || context.SearchProperty != "web" || context.CategoryId != 0
			|| !context.ComparisonConfirmed || !ValidRegion(context.Region))
		{
			return Invalid("google_trends_context_invalid");
		}
		if (request.LastBucketIsPartial is not bool lastPartial)
		{
			return Invalid("google_trends_partial_attestation_required");
		}
		DateTime lastStart = context.RangeEndUtc.AddDays(-1);
		if (lastPartial ? request.ExportedAtUtc < lastStart || request.ExportedAtUtc >= context.RangeEndUtc
			: request.ExportedAtUtc < context.RangeEndUtc)
		{
			return Invalid("google_trends_bucket_export_time_invalid");
		}
		if (request.Series is null || request.Series.Length is < 1 or > 8 || request.Series.Any(series => series is null
			|| series.ColumnIndex < 1 || series.ColumnIndex > request.Series.Length || series.UniverseId <= 0
			|| !ValidText(series.Header, 512) || !ValidText(series.Query, 256) || series.QueryKind is not ("search_term" or "topic"))
			|| request.Series.Select(series => series.ColumnIndex).Distinct().Count() != request.Series.Length
			|| request.Series.Select(series => series.UniverseId).Distinct().Count() != request.Series.Length)
		{
			return Invalid("google_trends_series_mapping_invalid");
		}
		if (request.CsvText is null || request.CsvText.Length == 0 || request.CsvText.Length > MaximumCsvBytes)
		{
			return Invalid("google_trends_csv_size_invalid");
		}
		byte[] csvBytes;
		try
		{
			csvBytes = s_utf8.GetBytes(request.CsvText);
		}
		catch (EncoderFallbackException)
		{
			return Invalid("google_trends_csv_encoding_invalid");
		}
		if (csvBytes.Length > MaximumCsvBytes)
		{
			return Invalid("google_trends_csv_size_invalid");
		}
		if (!TryReadCsv(request.CsvText, out List<string[]> rows))
		{
			return Invalid("google_trends_csv_malformed");
		}
		rows.RemoveAll(row => row.Length == 1 && string.IsNullOrWhiteSpace(row[0]));
		if (rows.Count > 0 && rows[0].Length == 1 && rows[0][0] == "Category: All categories")
		{
			rows.RemoveAt(0);
		}
		GoogleTrendsImportSeriesRequestDto[] orderedSeries = request.Series.OrderBy(series => series.ColumnIndex).ToArray();
		if (rows.Count == 0 || rows[0].Length != orderedSeries.Length + 1 || rows[0][0] != "Day"
			|| orderedSeries.Any(series => rows[0][series.ColumnIndex] != series.Header))
		{
			return Invalid("google_trends_csv_header_invalid");
		}
		int days = (context.RangeEndUtc - context.RangeStartUtc).Days;
		if (rows.Count != days + 1 || days * orderedSeries.Length > 360)
		{
			return Invalid("google_trends_csv_grid_invalid");
		}
		var seriesPoints = orderedSeries.Select(_ => new List<GoogleTrendsImportPointDto>(days)).ToArray();
		for (int day = 0; day < days; day++)
		{
			string[] row = rows[day + 1];
			DateTime expected = context.RangeStartUtc.AddDays(day);
			if (row.Length != orderedSeries.Length + 1 || !DateTime.TryParseExact(row[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
				DateTimeStyles.None, out DateTime date) || DateTime.SpecifyKind(date, DateTimeKind.Utc) != expected)
			{
				return Invalid("google_trends_csv_grid_invalid");
			}
			for (int column = 0; column < orderedSeries.Length; column++)
			{
				string raw = row[column + 1];
				if (!TryParseValue(raw, out decimal? index, out string kind))
				{
					return Invalid("google_trends_csv_value_invalid");
				}
				seriesPoints[column].Add(new GoogleTrendsImportPointDto(expected, expected.AddDays(1), index, raw, kind,
					lastPartial && day == days - 1));
			}
		}
		GoogleTrendsImportSeriesDto[] parsedSeries = orderedSeries.Select((series, column) => new GoogleTrendsImportSeriesDto(
			series.ColumnIndex, series.Header, series.UniverseId, series.QueryKind, series.Query, null, seriesPoints[column].ToArray())).ToArray();
		string csvHash = Hash(csvBytes);
		string contextHash = Hash(JsonSerializer.SerializeToUtf8Bytes(new
		{
			sourceId = "google_trends", metricDefinition = MetricDefinition, context,
			queries = orderedSeries.Select(series => new { series.ColumnIndex, series.Header, series.QueryKind, series.Query }).ToArray(),
			rawCsvSha256 = csvHash, request.ExportedAtUtc
		}));
		string payloadHash = Hash(JsonSerializer.SerializeToUtf8Bytes(new
		{
			sourceId = "google_trends", metricDefinition = MetricDefinition, request.SourceUrl, request.ExportedAtUtc, request.ImportedBy,
			request.LastBucketIsPartial, context, series = orderedSeries, rawCsvSha256 = csvHash
		}));
		return BackendResult<ParsedGoogleTrendsImport>.Success(new ParsedGoogleTrendsImport(payloadHash, contextHash, csvHash, context, parsedSeries));
	}

	private static bool ValidText(string? value, int maximumLength)
	{
		if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength || value.Any(char.IsControl))
		{
			return false;
		}
		try
		{
			s_utf8.GetByteCount(value);
			return true;
		}
		catch (EncoderFallbackException)
		{
			return false;
		}
	}

	private static bool ValidSourceUrl(string? value) => ValidText(value, 2048) && value == value!.Trim()
		&& Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps
		&& uri.Host == "trends.google.com" && uri.UserInfo.Length == 0 && uri.IsDefaultPort
		&& uri.AbsolutePath is "/trends/explore" or "/trends/explore/";

	private static bool ValidRegion(string? value)
	{
		if (value is null || value.Length > 16 || value.StartsWith('-') || value.EndsWith('-') || value.Contains("--", StringComparison.Ordinal))
		{
			return false;
		}
		return value.All(character => character is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
	}

	private static bool TryParseValue(string raw, out decimal? value, out string kind)
	{
		value = null;
		kind = "missing";
		if (raw.Length == 0)
		{
			return true;
		}
		if (raw == "<1")
		{
			kind = "below_one";
			return true;
		}
		if (raw == "0")
		{
			value = 0m;
			kind = "low_volume_or_zero";
			return true;
		}
		if (raw.All(character => character is >= '0' and <= '9')
			&& int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed is >= 1 and <= 100)
		{
			value = parsed;
			kind = "index";
			return true;
		}
		return false;
	}

	private static bool TryReadCsv(string csv, out List<string[]> rows)
	{
		rows = [];
		var row = new List<string>();
		var field = new StringBuilder();
		bool quoted = false;
		bool closedQuote = false;
		bool fieldStarted = false;
		int start = csv[0] == '\uFEFF' ? 1 : 0;
		for (int position = start; position < csv.Length; position++)
		{
			char character = csv[position];
			if (quoted)
			{
				if (character == '"')
				{
					if (position + 1 < csv.Length && csv[position + 1] == '"')
					{
						field.Append('"');
						position++;
					}
					else
					{
						quoted = false;
						closedQuote = true;
					}
				}
				else
				{
					field.Append(character);
				}
				continue;
			}
			if (character is ',' or '\r' or '\n')
			{
				row.Add(field.ToString());
				field.Clear();
				closedQuote = false;
				fieldStarted = false;
				if (character != ',')
				{
					rows.Add(row.ToArray());
					row.Clear();
					if (character == '\r' && position + 1 < csv.Length && csv[position + 1] == '\n')
					{
						position++;
					}
				}
			}
			else if (character == '"' && !fieldStarted)
			{
				quoted = true;
				fieldStarted = true;
			}
			else if (closedQuote || character == '"')
			{
				return false;
			}
			else
			{
				field.Append(character);
				fieldStarted = true;
			}
		}
		if (quoted)
		{
			return false;
		}
		if (row.Count > 0 || fieldStarted)
		{
			row.Add(field.ToString());
			rows.Add(row.ToArray());
		}
		return true;
	}

	private static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));

	private static BackendResult<ParsedGoogleTrendsImport> Invalid(string code) => BackendResult<ParsedGoogleTrendsImport>.Invalid(code);
}
