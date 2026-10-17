namespace Roblox.Trends.Application.Jobs;

public sealed record JobLease(Guid JobId, string JobType, string PayloadJson, string? SourceId, Guid LeaseToken, DateTime LeaseUntilUtc, int AttemptCount, string? CheckpointJson);
