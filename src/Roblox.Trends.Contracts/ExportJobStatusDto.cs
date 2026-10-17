namespace Roblox.Trends.Contracts;

public sealed record ExportJobStatusDto(
	Guid JobId,
	string Status,
	string Provider,
	string? FileUrl,
	string? ErrorCode,
	string? ErrorMessage);
