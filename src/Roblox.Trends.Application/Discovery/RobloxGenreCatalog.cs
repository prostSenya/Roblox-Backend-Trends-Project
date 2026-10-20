using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Audited 2026-10-19 global Explore catalog; not a claim about future provider availability.</summary>
public static class RobloxGenreCatalog
{
	public const string Version = "explore-global-2026-10-19";
	public const string EvidenceUrl = "https://apis.roblox.com/explore-api/v1/get-sorts";
	public const int MaximumNewGamesPerSort = 100;
	public const int MaximumSorts = 16;

	private static readonly RobloxDiscoverySortDto[] s_sorts =
	[
		new("top-trending", "Top Trending", "general", null, "announced", null),
		new("up-and-coming", "Up-and-Coming", "general", null, "announced", null),
		new("trending-in-action", "Trending in Action", "genre", "Action", "announced", null),
		new("trending-in-adventure", "Trending in Adventure", "genre", "Adventure", "announced", null),
		new("trending-in-entertainment", "Trending in Entertainment", "genre", "Entertainment", "announced", null),
		new("trending-in-obby-and-platformer", "Trending in Obby & Platformer", "genre", "Obby & Platformer", "announced", null),
		new("trending-in-party-and-casual", "Trending in Party & Casual", "genre", "Party & Casual", "announced", null),
		new("trending-in-puzzle", "Trending in Puzzle", "genre", "Puzzle", "announced", null),
		new("trending-in-rpg", "Trending in RPG", "genre", "RPG", "announced", null),
		new("trending-in-roleplay-and-avatar-sim", "Trending in Roleplay & Avatar Sim", "genre", "Roleplay & Avatar Sim", "announced", null),
		new("trending-in-shooter", "Trending in Shooter", "genre", "Shooter", "announced", null),
		new("trending-in-shopping", "Trending in Shopping", "genre", "Shopping", "announced", null),
		new("trending-in-simulation", "Trending in Simulation", "genre", "Simulation", "content_observed", null),
		new("trending-in-sports-and-racing", "Trending in Sports & Racing", "genre", "Sports & Racing", "announced", null),
		new("trending-in-strategy", "Trending in Strategy", "genre", "Strategy", "content_observed", null),
		new("trending-in-survival", "Trending in Survival", "genre", "Survival", "announced", null)
	];

	private static readonly RobloxDiscoveryGenreDto[] s_genres =
	[
		new("Action", "trending-in-action", "announced", null),
		new("Adventure", "trending-in-adventure", "announced", null),
		new("Education", null, "not_observed", "not_found_in_2026_10_19_global_catalog"),
		new("Entertainment", "trending-in-entertainment", "announced", null),
		new("Obby & Platformer", "trending-in-obby-and-platformer", "announced", null),
		new("Party & Casual", "trending-in-party-and-casual", "announced", null),
		new("Puzzle", "trending-in-puzzle", "announced", null),
		new("RPG", "trending-in-rpg", "announced", null),
		new("Roleplay & Avatar Sim", "trending-in-roleplay-and-avatar-sim", "announced", null),
		new("Shooter", "trending-in-shooter", "announced", null),
		new("Shopping", "trending-in-shopping", "announced", null),
		new("Simulation", "trending-in-simulation", "content_observed", null),
		new("Social", null, "not_observed", "not_found_in_2026_10_19_global_catalog"),
		new("Sports & Racing", "trending-in-sports-and-racing", "announced", null),
		new("Strategy", "trending-in-strategy", "content_observed", null),
		new("Survival", "trending-in-survival", "announced", null),
		new("Utility & Other", null, "not_observed", "not_found_in_2026_10_19_global_catalog")
	];

	private static readonly IReadOnlyList<RobloxDiscoverySortDto> s_readOnlySorts = Array.AsReadOnly(s_sorts);
	private static readonly IReadOnlyList<RobloxDiscoveryGenreDto> s_readOnlyGenres = Array.AsReadOnly(s_genres);
	static RobloxGenreCatalog()
	{
		if (s_sorts.Length != MaximumSorts || s_genres.Length != 17 ||
			s_sorts.Select(sort => sort.SortId).Distinct(StringComparer.Ordinal).Count() != MaximumSorts ||
			s_genres.Select(genre => genre.Name).Distinct(StringComparer.Ordinal).Count() != 17 ||
			s_sorts.Count(sort => sort.Kind == "general") != 2 ||
			s_sorts.Count(sort => sort.Kind == "genre") != 14 ||
			s_genres.Count(genre => genre.SortId is null) != 3 ||
			s_genres.Any(genre => genre.SortId is not null &&
				!s_sorts.Any(sort => sort.SortId == genre.SortId && sort.Kind == "genre" && sort.Genre == genre.Name)) ||
			s_sorts.Any(sort => sort.Kind == "genre" && s_genres.Count(genre => genre.SortId == sort.SortId) != 1))
		{
			throw new InvalidOperationException("Pinned Roblox genre catalog is internally inconsistent.");
		}
	}

	public static IReadOnlyList<RobloxDiscoverySortDto> Sorts => s_readOnlySorts;
	public static RobloxDiscoveryCatalogDto Read() => new(Version, new DateTime(2026, 10, 19, 0, 0, 0, DateTimeKind.Utc),
		EvidenceUrl, "all", "all", s_readOnlyGenres, s_readOnlySorts);

	public static IReadOnlyList<RobloxDiscoverySortDto> ValidatePlan(IReadOnlyList<string> sortIds)
	{
		if (sortIds is null || sortIds.Count != s_sorts.Length || sortIds.Count > MaximumSorts ||
			!sortIds.SequenceEqual(s_sorts.Select(sort => sort.SortId)))
			throw new ArgumentException("Invalid genre discovery plan.", nameof(sortIds));
		return s_readOnlySorts;
	}
}

