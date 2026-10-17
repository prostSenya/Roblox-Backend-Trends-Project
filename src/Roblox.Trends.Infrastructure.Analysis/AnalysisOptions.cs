using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Analysis;

internal static class AnalysisOptions
{
	public static bool IsSupported(AnalysisJobRequestDto request)
	{
		return AnalysisRequestValidator.Validate(request).Count == 0
			&& request.GoogleTrendsImportId != Guid.Empty
			&& (request.GoogleTrendsImportId is null || request.SourceIds.Contains("google_trends", StringComparer.Ordinal))
			&& request.PeriodPreset is "7d" or "14d" or "30d"
			&& request.Priority is "low" or "normal" or "high"
			&& request.SourceIds.All(source => source is "roblox" or "youtube" or "tiktok" or "google_trends" or "wordstat");
	}

	public static int GetPeriodDays(string preset) => preset switch
	{
		"7d" => 7,
		"14d" => 14,
		"30d" => 30,
		_ => throw new ArgumentException("analysis_options_not_supported", nameof(preset))
	};
}
