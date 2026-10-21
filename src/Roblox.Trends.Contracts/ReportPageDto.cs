namespace Roblox.Trends.Contracts;

/// <summary>Newest first, with an opaque continuation valid for five minutes. Retention applies on every read.</summary>
public sealed record ReportPageDto(
	IReadOnlyList<ReportListItemDto> Items,
	int PageSize,
	DateTime AsOfUtc,
	string? NextCursor);
