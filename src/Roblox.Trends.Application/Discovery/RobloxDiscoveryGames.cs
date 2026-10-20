using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Provider taxonomy and sort membership are independent; no genre is inferred from a sort.</summary>
public static class RobloxDiscoveryGames
{
	public static PagedResult<RobloxDiscoveryUniqueGameDto> Read(RobloxDiscoveryRunDto run, PageQuery page,
		string? sourceSortId, string? genreL1)
	{
		ArgumentNullException.ThrowIfNull(run);
		if (!page.IsValid) throw new ArgumentOutOfRangeException(nameof(page));
		var appearances = run.Charts.SelectMany(chart => chart.Games.Select(game => (chart, game)))
			.GroupBy(item => item.game.UniverseId);
		var result = new List<RobloxDiscoveryUniqueGameDto>();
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
			// Filter explicitly by observed game metadata, not by membership in a genre-labeled sort.
			if (genreL1 is not null && l1 != genreL1) continue;
			result.Add(new(group.Key, preferred.game.RootPlaceId, preferred.game.Name, l1, l2,
				"explore.get-sort-content.genreL1/genreL2", conflict, memberships));
		}
		var sorted = result.OrderBy(item => item.UniverseId).ToArray();
		return new(sorted.Skip((page.Page - 1) * page.PageSize).Take(page.PageSize).ToArray(),
			page.Page, page.PageSize, sorted.LongLength);
	}
}
