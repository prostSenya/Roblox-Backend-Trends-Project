namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class JobRow : RetainedRow
{
	public Guid JobId { get; set; }
	public string JobType { get; set; } = string.Empty;
	public string? SourceId { get; set; }
	public string Status { get; set; } = "queued";
	public string PayloadJson { get; set; } = "{}";
	public int Priority { get; set; }
	public int AttemptCount { get; set; }
	public int MaxAttempts { get; set; }
	public DateTime AvailableAtUtc { get; set; }
	public DateTime? StartedAtUtc { get; set; }
	public DateTime? FinishedAtUtc { get; set; }
	public string? LeaseOwner { get; set; }
	public Guid? LeaseToken { get; set; }
	public DateTime? LeaseUntilUtc { get; set; }
	public string? CheckpointJson { get; set; }
	public Guid? ResultId { get; set; }
	public string? ErrorCode { get; set; }
	public string? ErrorMessage { get; set; }
}
