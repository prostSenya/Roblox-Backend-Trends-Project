namespace Roblox.Trends.Application.Sources;

/// <summary>Unavailable/manual batches contain no fabricated observations.</summary>
public sealed record SourceBatch<T>(SourceAvailability Availability, IReadOnlyList<T> Items, string? Checkpoint, string? ReasonCode)
{
	/// <summary>Provider cooldown carried across persisted job attempts; null means no provider deadline.</summary>
	public DateTime? RetryNotBeforeUtc { get; init; }
}
