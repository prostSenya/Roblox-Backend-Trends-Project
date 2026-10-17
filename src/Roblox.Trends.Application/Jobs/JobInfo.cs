namespace Roblox.Trends.Application.Jobs;

public sealed record JobInfo(Guid JobId, string JobType, string Status, Guid? ResultId, string? ErrorCode);
