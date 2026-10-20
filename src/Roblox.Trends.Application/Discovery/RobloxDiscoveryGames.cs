using System.Globalization;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Provider taxonomy and sort membership are independent; no genre is inferred from a sort.</summary>
public static class RobloxDiscoveryGames
{
	public static PagedResult<RobloxDiscoveryUniqueGameDto> Read(RobloxDiscoveryRunDto run, PageQuery page,
		string? sourceSortId, string? genreL1, string? search = null, string? sortBy = null, bool bothGeneral = false)
	{
		ArgumentNullException.ThrowIfNull(run);
		if (!page.IsValid) throw new ArgumentOutOfRangeException(nameof(page));
		string? needle = search?.Trim();
		string? rankSortId = sortBy switch
		{
			"top_position" => "top-trending",
			"up_position" => "up-and-coming",
			"collection_position" when !bothGeneral => sourceSortId,
			_ => null
		};
		var appearances = run.Charts.SelectMany(chart => chart.Games.Select(game => (chart, game)))
			.GroupBy(item => item.game.UniverseId);
		var result = new List<(RobloxDiscoveryUniqueGameDto Game, long? Ccu, int? Position)>();
		foreach (var group in appearances)
		{
			// Prefer general lists, then the immutable plan order. Never resolve metadata conflicts by latest write.
			var preferred = group.First();
			string? l1 = group.Select(item => item.game.Genre).FirstOrDefault(value => value is not null);
			string? l2 = group.Select(item => item.game.GenreL2).FirstOrDefault(value => value is not null);
			bool conflict = group.Select(item => item.game.Genre).Where(value => value is not null).Select(value => value!).Distinct(StringComparer.Ordinal).Skip(1).Any()
				|| group.Select(item => item.game.GenreL2).Where(value => value is not null).Select(value => value!).Distinct(StringComparer.Ordinal).Skip(1).Any();
			var memberships = group.Select(item => new RobloxDiscoveryMembershipDto(item.chart.SortId,
				item.chart.Kind ?? "general", item.chart.SortGenre, item.game.Position,
				item.chart.FetchedAtUtc, item.chart.AppliedFilters, item.chart.Endpoint,
				item.game.Genre, item.game.GenreL2, "explore.get-sort-content.genreL1/genreL2")).ToArray();
			if (sourceSortId is not null && !memberships.Any(item => item.SortId == sourceSortId)) continue;
			if (bothGeneral && (!memberships.Any(item => item.SortId == "top-trending")
				|| !memberships.Any(item => item.SortId == "up-and-coming"))) continue;
			// Filter explicitly by observed game metadata, not by membership in a genre-labeled sort.
			if (genreL1 is not null && l1 != genreL1) continue;
			if (!string.IsNullOrEmpty(needle) && !preferred.game.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
				&& !group.Key.ToString(CultureInfo.InvariantCulture).Contains(needle, StringComparison.Ordinal)) continue;
			long? ccu = group.Select(item => item.game.PlayerCount).FirstOrDefault(value => value is not null);
			long? rootPlaceId = group.Select(item => item.game.RootPlaceId).FirstOrDefault(value => value is not null);
			int? position = rankSortId is null ? null : memberships.Where(item => item.SortId == rankSortId).Select(item => (int?)item.Position).Min();
			result.Add((new(group.Key, rootPlaceId, preferred.game.Name, l1, l2,
				"explore.get-sort-content.genreL1/genreL2", conflict, memberships), ccu, position));
		}
		var sorted = (sortBy switch
		{
			"ccu_desc" => result.OrderBy(item => item.Ccu is null).ThenByDescending(item => item.Ccu).ThenBy(item => item.Game.UniverseId),
			"ccu_asc" => result.OrderBy(item => item.Ccu is null).ThenBy(item => item.Ccu).ThenBy(item => item.Game.UniverseId),
			"top_position" or "up_position" or "collection_position" => result.OrderBy(item => item.Position is null).ThenBy(item => item.Position).ThenBy(item => item.Game.UniverseId),
			"name" => result.OrderBy(item => item.Game.Name, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), ignoreCase: true)).ThenBy(item => item.Game.UniverseId),
			_ => result.OrderBy(item => item.Game.UniverseId)
		}).ToArray();
		return new(sorted.Skip((page.Page - 1) * page.PageSize).Take(page.PageSize).Select(item => item.Game).ToArray(),
			page.Page, page.PageSize, sorted.LongLength);
	}
}
