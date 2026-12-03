using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Explicit one-day bootstrap. Neither restart nor periodic scheduling creates another pool.</summary>
public static class DiscoveryBootstrapPolicy
{
	public const string Version = "bootstrap-search-v1";
	public const int MaximumQueries = 48;
	private const string PlanKeyPrefix = "bootstrap91-";

	/// <summary>The reserved bootstrap namespace carries a search execution deadline, not an evidence TTL.</summary>
	public static bool IsBootstrapPlan(DiscoveryWorkPlan plan) =>
		plan.SourceId == "roblox_search" && plan.PlanVersion == DiscoverySourcePlanner.SearchVersion
		&& plan.MaximumWorkItems is >= 1 and <= MaximumQueries * 2
		&& plan.PlanKey.Length == PlanKeyPrefix.Length + 40
		&& plan.PlanKey.StartsWith(PlanKeyPrefix, StringComparison.Ordinal)
		&& plan.PlanKey.Skip(PlanKeyPrefix.Length).All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

	public static string[] NormalizeQueries(IReadOnlyList<string> queries)
	{
		ArgumentNullException.ThrowIfNull(queries);
		if (queries.Count is < 1 or > MaximumQueries)
		{
			throw new ArgumentException("Bootstrap requires 1..48 Search phrases.", nameof(queries));
		}
		return queries.Select(PeriodicDiscoveryPolicy.NormalizeQuery)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.Order(StringComparer.OrdinalIgnoreCase).ToArray();
	}

	public static void Validate(DiscoveryBootstrapConfiguration configuration)
	{
		ArgumentNullException.ThrowIfNull(configuration);
		if (configuration.StartedAtUtc.Kind != DateTimeKind.Utc || configuration.EndsAtUtc.Kind != DateTimeKind.Utc
			|| configuration.EndsAtUtc <= configuration.StartedAtUtc
			|| configuration.EndsAtUtc - configuration.StartedAtUtc > TimeSpan.FromHours(24)
			|| configuration.MaximumCatalogGames is < 1 or > 3000
			|| configuration.PagesPerQuery is < 1 or > 2)
		{
			throw new ArgumentException("Bootstrap requires UTC, a positive duration up to 24 hours, 1..3000 games and 1..2 pages.", nameof(configuration));
		}
		_ = NormalizeQueries(configuration.Queries);
	}

	public static bool IsActive(DiscoveryBootstrapConfiguration configuration, DateTime nowUtc)
	{
		Validate(configuration);
		if (nowUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("UTC required.", nameof(nowUtc));
		}
		return configuration.StartedAtUtc <= nowUtc && nowUtc < configuration.EndsAtUtc;
	}

	public static DiscoveryWorkPlan CreatePlan(DiscoveryBootstrapConfiguration configuration)
	{
		Validate(configuration);
		string[] queries = NormalizeQueries(configuration.Queries);
		string context = JsonSerializer.Serialize(new
		{
			Version,
			Start = configuration.StartedAtUtc.ToString("O", CultureInfo.InvariantCulture),
			End = configuration.EndsAtUtc.ToString("O", CultureInfo.InvariantCulture),
			Queries = queries.Select(query => query.ToUpperInvariant()).ToArray(),
			configuration.MaximumCatalogGames,
			configuration.PagesPerQuery
		});
		string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(context))).ToLowerInvariant();
		return new(PlanKeyPrefix + hash[..40], "roblox_search", DiscoverySourcePlanner.SearchVersion,
			configuration.EndsAtUtc, queries.Length * configuration.PagesPerQuery);
	}
}
