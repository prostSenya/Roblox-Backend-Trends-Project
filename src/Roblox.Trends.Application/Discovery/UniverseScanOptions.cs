namespace Roblox.Trends.Application.Discovery;

/// <summary>Bounded, opt-in discovery of newly allocated Universe IDs; never Place IDs.</summary>
public sealed class UniverseScanOptions
{
	public bool Enabled { get; init; }
	public long? StartingUniverseId { get; init; }
	public int MaximumBatchesPerDay { get; init; } = 2000;
	public int MaximumRecheckBatchesPerDay { get; init; } = 100;
	public int EmptyBatchesBeforePause { get; init; } = 4;
	public int RecheckDays { get; init; } = 7;

	public void Validate()
	{
		if (StartingUniverseId is <= 0 or >= long.MaxValue - 50
			|| MaximumBatchesPerDay is < 1 or > 20000
			|| MaximumRecheckBatchesPerDay is < 0 or > 2000
			|| EmptyBatchesBeforePause is < 2 or > 100 || RecheckDays is < 1 or > 14)
		{
			throw new ArgumentOutOfRangeException(nameof(UniverseScanOptions));
		}
	}
}
