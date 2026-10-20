using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

/// <summary>Group analytics use Task 19 windows; no second independent growth formula.</summary>
public static class MechanicTrendPolicy
{
	public const string Version = "roblox-label-trends-v1-draft";
	public const int MaximumCatalogGames = 20000;
	public const int MaximumLabelRelations = 100000;
	public const int MaximumDistinctLabels = 300;
}

/// <summary>Counts are scoped to retained games and current accepted/current-evidence labels.</summary>
public sealed record LabelTrendAggregate(
	int TotalGames,
	int MetricEligibleGames,
	int RisingGames,
	int FallingGames,
	int UnchangedGames,
	int UnknownGames,
	int PercentEligibleGames,
	decimal? PercentMedian,
	int VisitsDeltaEligibleGames,
	decimal? VisitsDeltaSum,
	string? VisitsDeltaUnavailableReason,
	IReadOnlyDictionary<string, int> IncompleteReasons);

public sealed record LabelTrendRow(string Label, LabelTrendAggregate Aggregate);

public sealed record LabelTrendReport(
	string LabelType,
	string Metric,
	string Unit,
	int Days,
	DateTime AsOfUtc,
	string GrowthPolicyVersion,
	string AggregatePolicyVersion,
	string MembershipScope,
	string Status,
	int? CatalogGames,
	int? LabeledGames,
	int? OverlappingGames,
	LabelTrendAggregate? AllGames,
	LabelTrendAggregate? UnlabeledGames,
	IReadOnlyList<LabelTrendRow> Labels);

public interface ILabelTrendReader
{
	Task<LabelTrendReport> ReadAsync(string labelType, string metric, int days, DateTime asOfUtc,
		CancellationToken cancellationToken);
}

/// <summary>Pure aggregation. Complete windows only; zero baselines never enter percent median.</summary>
public static class LabelTrendAggregator
{
	public static LabelTrendAggregate Summarize(IEnumerable<GrowthWindow?> windows, string metric)
	{
		ArgumentNullException.ThrowIfNull(windows);
		if (metric is not ("ccu" or "visits"))
		{
			throw new ArgumentOutOfRangeException(nameof(metric));
		}

		int total = 0;
		int valid = 0;
		int rising = 0;
		int falling = 0;
		int unchanged = 0;
		int percentCount = 0;
		int visitsCount = 0;
		decimal? visitsSum = null;
		string? visitsSumReason = null;
		var percents = new List<decimal>();
		var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
		foreach (GrowthWindow? window in windows)
		{
			total++;
			if (window is not { Status: "complete", Change: not null })
			{
				string reason = window?.Reason ?? (window is null ? "no_observations" : "missing_change");
				reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
				continue;
			}

			valid++;
			decimal delta = window.Change.Difference;
			if (delta > 0)
			{
				rising++;
			}
			else if (delta < 0)
			{
				falling++;
			}
			else
			{
				unchanged++;
			}

			if (window.Change.Percent is decimal percent)
			{
				percents.Add(percent);
				percentCount++;
			}

			if (metric == "visits")
			{
				visitsCount++;
				if (visitsSumReason is null)
				{
					try
					{
						visitsSum = (visitsSum ?? 0m) + delta;
					}
					catch (OverflowException)
					{
						visitsSum = null;
						visitsSumReason = "aggregate_overflow";
					}
				}
			}
		}

		percents.Sort();
		decimal? median = percents.Count == 0 ? null : percents.Count % 2 == 1
			? percents[percents.Count / 2]
			: percents[(percents.Count / 2) - 1] / 2m + percents[percents.Count / 2] / 2m;
		return new(total, valid, rising, falling, unchanged, total - valid,
			percentCount, median, visitsCount, visitsSum, visitsSumReason, reasons);
	}
}
