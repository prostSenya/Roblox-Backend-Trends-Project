namespace Roblox.Trends.Application.Sources;

/// <summary>Unavailable/manual batches contain no fabricated observations.</summary>
public sealed record SourceBatch<T>(SourceAvailability Availability, IReadOnlyList<T> Items, string? Checkpoint, string? ReasonCode);
