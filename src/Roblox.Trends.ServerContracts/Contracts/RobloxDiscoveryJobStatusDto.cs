namespace Roblox.Trends.Contracts;

public sealed record RobloxDiscoveryJobStatusDto(Guid JobId, string Status, string? ErrorCode, Guid? RunId);
