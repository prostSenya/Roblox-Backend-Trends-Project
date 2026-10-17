namespace Roblox.Trends.Contracts;

public sealed record CollectionJobStatusDto(Guid JobId, string Status, string? ErrorCode);
