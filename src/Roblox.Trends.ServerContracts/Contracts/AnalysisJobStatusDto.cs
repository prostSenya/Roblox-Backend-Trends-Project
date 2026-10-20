namespace Roblox.Trends.Contracts;

public sealed record AnalysisJobStatusDto(
	Guid JobId,
	string Status,
	Guid? SnapshotId,
	string? ErrorCode,
	string? ErrorMessage);
