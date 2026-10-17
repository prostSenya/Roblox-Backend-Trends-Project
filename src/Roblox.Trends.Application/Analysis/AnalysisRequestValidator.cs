using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Analysis;

public static class AnalysisRequestValidator
{
	private const int MaximumSelections = 100;
	private const int MaximumTokenLength = 64;

	public static IReadOnlyDictionary<string, string[]> Validate(AnalysisJobRequestDto request)
	{
		ArgumentNullException.ThrowIfNull(request);
		var errors = new Dictionary<string, string[]>();
		ValidateToken(request.PeriodPreset, "periodPreset", errors);
		ValidateToken(request.Priority, "priority", errors);
		ValidateSelections(request.SourceIds, "sourceIds", true, errors);
		ValidateSelections(request.Regions, "regions", false, errors);
		ValidateSelections(request.Languages, "languages", false, errors);
		if (request.GoogleTrendsImportId == Guid.Empty || request.GoogleTrendsImportId.HasValue
			&& request.SourceIds?.Contains("google_trends", StringComparer.Ordinal) != true)
		{
			errors["googleTrendsImportId"] = ["Select a nonempty import ID and include google_trends in sourceIds."];
		}

		if (request.Filters is null)
		{
			errors["filters"] = ["Filters must be provided, even when no filters are selected."];
		}
		else
		{
			if (request.Filters.UniverseIds is null || request.Filters.UniverseIds.Length > MaximumSelections ||
				request.Filters.UniverseIds.Any(id => id <= 0))
			{
				errors["filters.universeIds"] = ["Provide an array of at most 100 positive Universe IDs."];
			}

			if (request.Filters.Mechanic?.Length > MaximumTokenLength || request.Filters.Theme?.Length > MaximumTokenLength)
			{
				errors["filters"] = ["Mechanic and theme filters must not exceed 64 characters."];
			}
		}

		return errors;
	}

	private static void ValidateToken(string? value, string key, IDictionary<string, string[]> errors)
	{
		if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumTokenLength)
		{
			errors[key] = ["Provide a nonempty value of at most 64 characters."];
		}
	}

	private static void ValidateSelections(string[]? values, string key, bool requireItem, IDictionary<string, string[]> errors)
	{
		if (values is null || values.Length > MaximumSelections || (requireItem && values.Length == 0) ||
			values.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > MaximumTokenLength))
		{
			errors[key] = ["Provide an array of at most 100 nonempty values of at most 64 characters; sources must not be empty."];
		}
	}
}
