namespace Roblox.Trends.Application.Discovery;

public sealed record UniverseScanJobPayload(long[] UniverseIds, DateTime ScanDayUtc,
	long LastFoundUniverseId, int ConsecutiveEmptyBatches, bool IsRecheck = false, Guid? OriginalJobId = null)
{
	public const string JobType = "universe_scan";
	public const string SourceId = "roblox_universe_scan";
	public const int MaximumBatchSize = 50;
	public const string Version = "universe-scan-v1";

	public void Validate()
	{
		if (UniverseIds is not { Length: > 0 and <= MaximumBatchSize }
			|| UniverseIds.Any(id => id <= 0 || id >= long.MaxValue)
			|| UniverseIds.Distinct().Count() != UniverseIds.Length
			|| !UniverseIds.SequenceEqual(UniverseIds.Order())
			|| ScanDayUtc.Kind != DateTimeKind.Utc || ScanDayUtc.TimeOfDay != TimeSpan.Zero
			|| LastFoundUniverseId <= 0 || ConsecutiveEmptyBatches is < 0 or > 100
			|| IsRecheck != OriginalJobId.HasValue || OriginalJobId == Guid.Empty
			|| !IsRecheck && UniverseIds.Zip(UniverseIds.Skip(1), (a, b) => b - a).Any(gap => gap != 1))
		{
			throw new ArgumentException("Invalid Universe scan payload.");
		}
	}
}

/// <summary>Per-request facts, retained with their job; missing IDs never inherit a new first-seen time.</summary>
public sealed record UniverseScanCheckpoint(long NextUniverseId, long LastFoundUniverseId,
	int ConsecutiveEmptyBatches, long[] MissingUniverseIds);
