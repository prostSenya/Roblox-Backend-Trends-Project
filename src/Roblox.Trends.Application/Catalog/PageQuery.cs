namespace Roblox.Trends.Application.Catalog;

public sealed record PageQuery(int Page = 1, int PageSize = 25)
{
	public const int MaximumPageSize = 100;
	public const int MaximumPage = 1000000;
	public bool IsValid => Page is > 0 and <= MaximumPage && PageSize is > 0 and <= MaximumPageSize;
}
