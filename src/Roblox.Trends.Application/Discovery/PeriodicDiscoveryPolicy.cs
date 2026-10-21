using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Approved opt-in first contour; finite current windows, never historical catch-up.</summary>
public static class PeriodicDiscoveryPolicy
{
	public const string Version = "periodic-research-v1";
	public const int MaximumSearchQueries = 3;
	public const int SearchPagesPerQuery = 2;
	public const int MaximumRecommendationSeeds = 2;
	public const int MaximumRecommendationWork = 6;
	public const int MaximumRecommendationDepth = 1;
	public const int MaximumCreatorSeeds = 2;
	public const int LifecycleDays = 3;
	private static readonly Regex s_whitespace = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	public static string[] NormalizeManualQueries(IReadOnlyList<string> queries)
	{
		ArgumentNullException.ThrowIfNull(queries);
		if (queries.Count > MaximumSearchQueries)
		{
			throw new ArgumentException("At most three manual Search phrases are allowed.", nameof(queries));
		}
		return queries.Select(NormalizeQuery).Distinct(StringComparer.OrdinalIgnoreCase)
			.Order(StringComparer.OrdinalIgnoreCase).ToArray();
	}

	public static string NormalizeQuery(string query)
	{
		if (query is null || query.Any(char.IsControl))
		{
			throw new ArgumentException("Search phrase must contain no control characters.", nameof(query));
		}
		string normalized = s_whitespace.Replace(query.Normalize(NormalizationForm.FormKC), " ").Trim();
		if (normalized.Length is < 1 or > 128 || normalized.Any(char.IsControl))
		{
			throw new ArgumentException("Search phrase must have 1..128 non-control characters.", nameof(query));
		}
		return normalized;
	}

	public static void Validate(PeriodicDiscoveryConfiguration configuration)
	{
		ArgumentNullException.ThrowIfNull(configuration);
		string[] manual = NormalizeManualQueries(configuration.ManualSearchQueries);
		if (configuration.GeneratedSearchQueries is < 0 or > MaximumSearchQueries
			|| manual.Length + configuration.GeneratedSearchQueries > MaximumSearchQueries)
		{
			throw new ArgumentException("At most three combined manual/generated Search phrases are allowed.", nameof(configuration));
		}
	}

	public static bool IsEnabled(string sourceId, PeriodicDiscoveryConfiguration configuration) => sourceId switch
	{
		"roblox_search" => configuration.SearchEnabled,
		"roblox_recommendations" => configuration.RecommendationsEnabled,
		"roblox_developer" => configuration.DeveloperEnabled,
		_ => throw new ArgumentException("Unsupported recurring source.", nameof(sourceId))
	};

	public static DiscoveryWorkPlan CreatePlan(string sourceId, PeriodicDiscoveryConfiguration configuration, DateTime nowUtc)
	{
		Validate(configuration);
		DateTime window = WindowStartUtc(sourceId, nowUtc);
		int hours = sourceId == "roblox_developer" ? 24 : 6;
		string context = sourceId == "roblox_search"
			? JsonSerializer.Serialize(new { Manual = NormalizeManualQueries(configuration.ManualSearchQueries)
				.Select(query => query.ToUpperInvariant()).ToArray(), Generated = configuration.GeneratedSearchQueries })
			: "retained-seeds-v1";
		string key = "research83-" + Hash($"{Version}\n{sourceId}\n{context}\n{window.ToString("O", CultureInfo.InvariantCulture)}")[..40];
		return sourceId switch
		{
			"roblox_search" => new(key, sourceId, DiscoverySourcePlanner.SearchVersion,
				window.AddHours(hours + 1), MaximumSearchQueries * SearchPagesPerQuery),
			"roblox_recommendations" => new(key, sourceId, DiscoverySourcePlanner.RecommendationsGraphVersion,
				window.AddHours(hours + 1), MaximumRecommendationWork),
			"roblox_developer" => new(key, sourceId, "roblox-developer-verified-v1",
				window.AddHours(hours + 1), MaximumCreatorSeeds),
			_ => throw new ArgumentException("Unsupported recurring source.", nameof(sourceId))
		};
	}

	public static DateTime WindowStartUtc(string sourceId, DateTime nowUtc)
	{
		if (nowUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("UTC required.", nameof(nowUtc));
		}
		return sourceId switch
		{
			"roblox_search" or "roblox_recommendations" => nowUtc.Date.AddHours(nowUtc.Hour / 6 * 6),
			"roblox_developer" => nowUtc.Date,
			_ => throw new ArgumentException("Unsupported recurring source.", nameof(sourceId))
		};
	}

	public static IReadOnlyList<DiscoveryWorkPlan> ActivePlans(string sourceId,
		PeriodicDiscoveryConfiguration configuration, DateTime nowUtc)
	{
		DateTime window = WindowStartUtc(sourceId, nowUtc);
		DiscoveryWorkPlan current = CreatePlan(sourceId, configuration, nowUtc);
		return nowUtc < window.AddHours(1) && window > DateTime.MinValue
			? [CreatePlan(sourceId, configuration, window.AddTicks(-1)), current]
			: [current];
	}

	public static string SearchSessionId(DiscoveryWorkPlan plan) =>
		new Guid(Convert.FromHexString(Hash(plan.PlanKey)[..32])).ToString("D");

	public static string QueryKey(string query) => Hash(NormalizeQuery(query).ToUpperInvariant());

	public static bool IsLifecycleCaptureDue(DateTime nowUtc)
	{
		if (nowUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("UTC required.", nameof(nowUtc));
		}
		return nowUtc.TimeOfDay >= TimeSpan.FromMinutes(5);
	}

	private static string Hash(string value) =>
		Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
