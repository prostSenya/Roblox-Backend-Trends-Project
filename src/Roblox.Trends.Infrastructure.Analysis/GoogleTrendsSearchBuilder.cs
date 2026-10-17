using System.Globalization;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Analysis;

public static class GoogleTrendsSearchBuilder
{
	private const string MetricDefinition = "google_trends_web_relative_interest_v1";
	private static readonly string[] s_limitations = ["manual_reported_import_not_independently_verified",
		"relative_index_not_absolute_search_volume", "query_to_game_mapping_is_manual", "single_explicit_import_context",
		"zero_low_volume_missing_and_partial_are_not_imputed"];

	public static IReadOnlyDictionary<long, GoogleTrendsSearchEvidenceDto> Build(AnalysisInput input)
	{
		ArgumentNullException.ThrowIfNull(input);
		return input.Games.Select(game => game.UniverseId).Distinct().Order().ToDictionary(id => id, id => BuildGame(input, id));
	}

	private static GoogleTrendsSearchEvidenceDto BuildGame(AnalysisInput input, long universeId)
	{
		if (input.Request.GoogleTrendsImportId is not Guid importId)
		{
			return Evidence(input, null, null, null, "google_trends_import_not_selected");
		}
		if (input.Request.SourceIds?.Contains("google_trends", StringComparer.Ordinal) != true)
		{
			return Evidence(input, null, null, null, "google_trends_source_not_selected");
		}
		GoogleTrendsImportDto? batch = input.GoogleTrendsImport;
		if (batch is null)
		{
			return Evidence(input, null, null, null, "google_trends_import_missing");
		}
		if (importId == Guid.Empty || batch.Id != importId)
		{
			return Evidence(input, null, null, null, "google_trends_import_mismatch");
		}
		if (input.CapturedAtUtc.Kind != DateTimeKind.Utc || input.PeriodEndUtc.Kind != DateTimeKind.Utc
			|| input.PeriodEndUtc > input.CapturedAtUtc || batch.SourceId != "google_trends" || batch.DataQuality != "manual_reported"
			|| batch.MetricDefinition != MetricDefinition || !ValidHash(batch.ContextHash) || !ValidHash(batch.RawCsvSha256)
			|| !ValidSourceUrl(batch.SourceUrl) || !ValidText(batch.ImportedBy, 128) || batch.ImportedBy != batch.ImportedBy.Trim()
			|| batch.PersistedAtUtc.Kind != DateTimeKind.Utc || batch.PersistedAtUtc > input.CapturedAtUtc
			|| batch.ExpiresAtUtc.Kind != DateTimeKind.Utc || batch.ExpiresAtUtc <= input.CapturedAtUtc
			|| batch.ExportedAtUtc.Kind != DateTimeKind.Utc || batch.ExportedAtUtc > input.CapturedAtUtc)
		{
			return Evidence(input, batch, null, null, "google_trends_import_metadata_invalid");
		}
		GoogleTrendsImportContextDto? context = batch.Context;
		if (context is null || context.RangeStartUtc.Kind != DateTimeKind.Utc || context.RangeEndUtc.Kind != DateTimeKind.Utc
			|| context.RangeStartUtc.TimeOfDay != TimeSpan.Zero || context.RangeEndUtc.TimeOfDay != TimeSpan.Zero
			|| context.RangeEndUtc <= context.RangeStartUtc || (context.RangeEndUtc - context.RangeStartUtc).Days is < 30 or > 45
			|| context.TimeZone != "UTC" || context.SearchProperty != "web" || context.CategoryId != 0
			|| !context.ComparisonConfirmed || !ValidRegion(context.Region))
		{
			return Evidence(input, batch, null, null, "google_trends_context_invalid");
		}
		if (input.Request.Languages is null || input.Request.Languages.Length != 0)
		{
			return Evidence(input, batch, null, null, "google_trends_language_scope_unsupported");
		}
		if (input.Request.Regions is null || (input.Request.Regions.Length == 0 ? context.Region != ""
			: input.Request.Regions.Length != 1 || input.Request.Regions[0] != context.Region))
		{
			return Evidence(input, batch, null, null, "google_trends_region_scope_mismatch");
		}
		int days = (context.RangeEndUtc - context.RangeStartUtc).Days;
		if (batch.Series is null || batch.Series.Count is < 1 or > 8 || batch.Series.Any(series => series is null
			|| series.ColumnIndex < 1 || series.ColumnIndex > batch.Series.Count || series.UniverseId <= 0
			|| !ValidText(series.Header, 512) || !ValidText(series.Query, 256) || series.QueryKind is not ("search_term" or "topic")
			|| series.Points is null || series.Points.Count != days || series.Points.Any(point => point is null))
			|| batch.Series.Select(series => series.ColumnIndex).Distinct().Count() != batch.Series.Count || days * batch.Series.Count > 360)
		{
			return Evidence(input, batch, null, null, "google_trends_series_grid_invalid");
		}
		GoogleTrendsImportSeriesDto[] seriesRows = batch.Series.OrderBy(series => series.ColumnIndex)
			.Select(series => series with { Points = series.Points.OrderBy(point => point.WindowStartUtc).ThenBy(point => point.WindowEndUtc).ToArray() }).ToArray();
		bool lastPartial = seriesRows[0].Points[^1].IsPartial;
		foreach (GoogleTrendsImportSeriesDto series in seriesRows)
		{
			for (int day = 0; day < days; day++)
			{
				GoogleTrendsImportPointDto point = series.Points[day];
				DateTime expected = context.RangeStartUtc.AddDays(day);
				if (point.WindowStartUtc.Kind != DateTimeKind.Utc || point.WindowEndUtc.Kind != DateTimeKind.Utc
					|| point.WindowStartUtc != expected || point.WindowEndUtc != expected.AddDays(1)
					|| point.IsPartial != (lastPartial && day == days - 1))
				{
					return Evidence(input, batch, null, null, "google_trends_series_grid_invalid");
				}
			}
		}
		DateTime end = lastPartial ? context.RangeEndUtc.AddDays(-1) : context.RangeEndUtc;
		if (lastPartial ? batch.ExportedAtUtc < end || batch.ExportedAtUtc >= context.RangeEndUtc : batch.ExportedAtUtc < end)
		{
			return Evidence(input, batch, null, end, "google_trends_bucket_export_time_invalid");
		}
		if (end > input.PeriodEndUtc)
		{
			return Evidence(input, batch, null, end, "google_trends_window_future");
		}
		if (input.PeriodEndUtc - end > TimeSpan.FromHours(48))
		{
			return Evidence(input, batch, null, end, "google_trends_window_stale");
		}
		GoogleTrendsImportSeriesDto[] selected = seriesRows.Where(series => series.UniverseId == universeId).ToArray();
		if (selected.Length != 1)
		{
			return Evidence(input, batch, null, end, selected.Length == 0 ? "google_trends_game_unmapped" : "google_trends_game_mapping_ambiguous");
		}
		GoogleTrendsImportSeriesDto matched = selected[0];
		if (input.GamePersistedAtUtc is null || !input.GamePersistedAtUtc.TryGetValue(universeId, out DateTime gamePersisted)
			|| gamePersisted.Kind != DateTimeKind.Utc || gamePersisted > input.CapturedAtUtc
			|| matched.GamePersistedAtUtc is not DateTime mappedPersisted || mappedPersisted.Kind != DateTimeKind.Utc
			|| mappedPersisted > input.CapturedAtUtc || mappedPersisted != gamePersisted)
		{
			return Evidence(input, batch, matched, end, "google_trends_game_incarnation_mismatch");
		}
		GoogleTrendsImportPointDto[] current = matched.Points.Where(point => point.WindowStartUtc >= end.AddDays(-7) && point.WindowEndUtc <= end).ToArray();
		GoogleTrendsImportPointDto[] previous = matched.Points.Where(point => point.WindowStartUtc >= end.AddDays(-14)
			&& point.WindowEndUtc <= end.AddDays(-7)).ToArray();
		var limitations = new List<string>(s_limitations);
		(decimal? currentMean, int currentCount) = Mean(current, "current", limitations);
		(decimal? previousMean, int previousCount) = Mean(previous, "previous", limitations);
		GoogleTrendsSearchEvidenceDto evidence = Evidence(input, batch, matched, end);
		return evidence with { CurrentUsablePointCount = currentCount, PreviousUsablePointCount = previousCount,
			InterestMean7d = currentMean, PreviousMean7d = previousMean, Delta = currentMean - previousMean,
			Limitations = Ordered(limitations) };
	}

	private static (decimal? Mean, int Count) Mean(IReadOnlyList<GoogleTrendsImportPointDto> points, string window, List<string> limitations)
	{
		int count = 0;
		decimal sum = 0m;
		foreach (GoogleTrendsImportPointDto point in points)
		{
			if (!point.IsPartial && point.ValueKind == "index" && point.IndexValue is decimal value && value is >= 1m and <= 100m
				&& decimal.Truncate(value) == value && point.RawValue is { Length: > 0 } raw
				&& raw.All(character => character is >= '0' and <= '9')
				&& int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed == value)
			{
				count++;
				sum += value;
			}
			else
			{
				string reason = point.IsPartial ? "partial" : point.ValueKind is "low_volume_or_zero" or "below_one" or "missing"
					? point.ValueKind : "value_invalid";
				limitations.Add($"google_trends_{window}_{reason}");
			}
		}
		if (points.Count != 7 || count != 7)
		{
			limitations.Add($"google_trends_{window}_incomplete");
			return (null, count);
		}
		return (sum / 7m, count);
	}

	private static GoogleTrendsSearchEvidenceDto Evidence(AnalysisInput input, GoogleTrendsImportDto? batch,
		GoogleTrendsImportSeriesDto? series, DateTime? end, string? reason = null) => new("google_trends",
		batch?.Id ?? input.Request.GoogleTrendsImportId, batch?.ContextHash, batch?.RawCsvSha256, batch?.SourceUrl,
		batch?.DataQuality, batch?.MetricDefinition, batch?.ImportedBy, batch?.ExportedAtUtc, batch?.Context, series,
		input.PeriodEndUtc, end, end?.AddDays(-7), end?.AddDays(-14), 0, 0, null, null, null,
		Ordered(reason is null ? s_limitations : s_limitations.Append(reason)));

	private static bool ValidText(string? value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(char.IsControl);

	private static bool ValidHash(string? value) => value is { Length: 64 } && value.All(character => character is >= 'a' and <= 'f' or >= '0' and <= '9');

	private static bool ValidSourceUrl(string? value) => ValidText(value, 2048) && value == value!.Trim()
		&& Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "trends.google.com"
		&& uri.UserInfo.Length == 0 && uri.IsDefaultPort && uri.AbsolutePath is "/trends/explore" or "/trends/explore/";

	private static bool ValidRegion(string? value) => value is not null && value.Length <= 16 && !value.StartsWith('-')
		&& !value.EndsWith('-') && !value.Contains("--", StringComparison.Ordinal)
		&& value.All(character => character is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');

	private static string[] Ordered(IEnumerable<string> values) => values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
}
