using Roblox.Trends.Application.Catalog;

namespace Roblox.Trends.Application.Analysis;

public sealed record ProductLabelRankingQuery(PageQuery Pagination, string LabelType = "mechanic", string SortBy = "opportunity")
{
	public bool IsValid => Pagination is { IsValid: true } && LabelType is "mechanic" or "theme" or "social_format"
		&& SortBy is "opportunity" or "growth" or "popularity" or "label";
}
