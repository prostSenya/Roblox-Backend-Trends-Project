using Roblox.Trends.Application.Catalog;

namespace Roblox.Trends.Application.Analysis;

public sealed record ProductGameRankingQuery(PageQuery Pagination, string SortBy = "opportunity",
	string? Search = null, string? Mechanic = null, string? Theme = null, string? Phase = null)
{
	public bool IsValid => Pagination is { IsValid: true } && SortBy is "opportunity" or "growth" or "popularity" or "name"
		&& Search?.Length is not > 200 && Mechanic?.Length is not > 80 && Theme?.Length is not > 80
		&& Phase is null or "emerging" or "growing" or "hot" or "stable" or "cooling" or "insufficient_history";
}
