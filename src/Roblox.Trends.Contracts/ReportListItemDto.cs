namespace Roblox.Trends.Contracts;

/// <summary>A retained report has the same identity as its immutable analysis snapshot.</summary>
public sealed record ReportListItemDto(
	Guid SnapshotId,
	string AlgorithmVersion,
	DateTime CreatedAtUtc,
	DateTime PeriodStartUtc,
	DateTime PeriodEndUtc,
	DateTime ExpiresAtUtc);
