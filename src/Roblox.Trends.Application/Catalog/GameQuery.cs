namespace Roblox.Trends.Application.Catalog;

public sealed record GameQuery(PageQuery Pagination, string? Search, string? Mechanic, string? Theme);
