namespace Roblox.Trends.Contracts;

public sealed record ProductLabelRankingPageDto(ProductRankingContextDto Context, string LabelType, string SortBy,
	PagedResult<ProductLabelRankingDto> Labels);
