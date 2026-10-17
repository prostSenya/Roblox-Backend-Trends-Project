using System.Collections.ObjectModel;

namespace Roblox.Trends.Domain.Analytics;

/// <summary>
/// Normalizes one comparable cohort within one snapshot. Callers must partition observations
/// by identical sourceId, metricKey, unitScale, region and language, and by comparable windows
/// under the snapshot's explicit temporal policy. Entity IDs identify members within that cohort.
/// </summary>
public static class MetricNormalizer
{
	public const string InsufficientComparison = "insufficient_comparison";

	public static IReadOnlyDictionary<long, decimal?> Normalize(IReadOnlyDictionary<long, decimal> values)
	{
		return NormalizeWithReason(values).Values;
	}

	public static NormalizationResult NormalizeWithReason(IReadOnlyDictionary<long, decimal> values)
	{
		ArgumentNullException.ThrowIfNull(values);

		var normalized = new SortedDictionary<long, decimal?>();
		if (values.Count == 0)
		{
			return new NormalizationResult(
				new ReadOnlyDictionary<long, decimal?>(normalized),
				InsufficientComparison);
		}

		decimal minimum = values.Values.Min();
		decimal maximum = values.Values.Max();
		bool isComparable = minimum != maximum;

		// Scaling only a range that would overflow preserves the ordinary decimal calculation.
		// Divide by four so even the rounded halves of decimal extrema cannot overflow.
		decimal divisor = minimum < 0m && maximum > 0m && maximum > decimal.MaxValue + minimum
			? 4m
			: 1m;
		decimal scaledMinimum = minimum / divisor;
		decimal range = maximum / divisor - scaledMinimum;

		foreach ((long entityId, decimal value) in values)
		{
			normalized.Add(entityId, isComparable ? (value / divisor - scaledMinimum) / range : null);
		}

		return new NormalizationResult(
			new ReadOnlyDictionary<long, decimal?>(normalized),
			isComparable ? null : InsufficientComparison);
	}
}
