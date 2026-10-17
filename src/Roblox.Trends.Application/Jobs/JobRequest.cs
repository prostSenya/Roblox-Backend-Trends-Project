namespace Roblox.Trends.Application.Jobs;

public sealed record JobRequest(string JobType, string PayloadJson, string? SourceId = null, int Priority = 0, int MaxAttempts = 3, Guid? JobId = null);
