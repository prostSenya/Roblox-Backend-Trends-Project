namespace Roblox.Trends.Contracts;

public sealed record ProductGameRankingPageDto(ProductRankingContextDto Context, string SortBy,
	PagedResult<GameListItemDto> Games, IReadOnlyDictionary<long, IReadOnlyList<string>> MissingReasons);
