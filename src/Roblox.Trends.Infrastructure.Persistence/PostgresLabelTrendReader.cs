using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Retained catalog with current accepted/current-evidence classification membership.
/// asOfUtc anchors observations, NOT historic reconstruction of label review decisions.
/// </summary>
public sealed class PostgresLabelTrendReader(TrendsDbContext db) : ILabelTrendReader
{
	private const int ReadBatch = 200;
	private static readonly TimeSpan HistoryHorizon = TimeSpan.FromDays(15);
	private const string MembershipScope = "current_retained_accepted_labels_not_historical_asof";

	public async Task<LabelTrendReport> ReadAsync(string labelType, string metric, int days,
		DateTime asOfUtc, CancellationToken cancellationToken)
	{
		if (labelType is not ("mechanic" or "theme") || metric is not ("ccu" or "visits")
			|| GameGrowthPolicy.PeriodsInDays.Contains(days) == false || asOfUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("Invalid label trend request.");
		}

		await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
		long[] ids = await db.Games.AsNoTracking().OrderBy(game => game.UniverseId)
			.Select(game => game.UniverseId).Take(MechanicTrendPolicy.MaximumCatalogGames + 1)
			.ToArrayAsync(cancellationToken);
		if (ids.Length > MechanicTrendPolicy.MaximumCatalogGames)
		{
			return CapacityExceeded(labelType, metric, days, asOfUtc);
		}

		// Query only retained, accepted, current-evidence labels attached to retained game IDs.
		// Chunking avoids giant parameter arrays and never casts a PlaceId to UniverseId.
		var memberships = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
		var labeledIds = new HashSet<long>();
		var membershipCounts = new Dictionary<long, int>();
		int relations = 0;
		foreach (long[] chunk in ids.Chunk(ReadBatch))
		{
			string[] targets = chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
			var canonical = chunk.ToHashSet();
			var rows = await db.Classifications.AsNoTracking()
				.Where(row => row.TargetKind == "game" && targets.Contains(row.TargetId)
					&& row.LabelType == labelType && row.Status == "accepted" && row.EvidenceCurrent)
				.Select(row => new { row.TargetId, row.LabelValue })
				.ToArrayAsync(cancellationToken);
			foreach (var row in rows)
			{
				// Historical or malformed target IDs do not become catalog games.
				if (long.TryParse(row.TargetId, NumberStyles.None, CultureInfo.InvariantCulture, out long id) == false
					|| canonical.Contains(id) == false || string.IsNullOrWhiteSpace(row.LabelValue))
				{
					continue;
				}

				if (memberships.TryGetValue(row.LabelValue, out var group) == false)
				{
					group = [];
					memberships.Add(row.LabelValue, group);
				}
				if (group.Add(id))
				{
					relations++;
					labeledIds.Add(id);
					membershipCounts[id] = membershipCounts.GetValueOrDefault(id) + 1;
				}
				if (relations > MechanicTrendPolicy.MaximumLabelRelations
					|| memberships.Count > MechanicTrendPolicy.MaximumDistinctLabels)
				{
					return CapacityExceeded(labelType, metric, days, asOfUtc);
				}
			}
		}

		DateTime nowUtc = db.RetentionNowUtc;
		DateTime sinceUtc = asOfUtc - HistoryHorizon;
		var windows = new Dictionary<long, GrowthWindow?>(ids.Length);
		foreach (long[] chunk in ids.Chunk(ReadBatch))
		{
			var observations = await db.GameObservations.AsNoTracking()
				.Where(row => chunk.Contains(row.UniverseId) && row.SourceId == "roblox"
					&& row.EntityKind == "game" && row.MetricKey == metric
					&& row.UnitScale == (metric == "ccu" ? "concurrent_players" : "count")
					&& row.DataQuality == "observed" && row.Region == null && row.Language == null
					&& row.WindowStartUtc == row.ObservedAtUtc && row.WindowEndUtc == row.ObservedAtUtc
					&& row.Value >= 0 && row.Value == decimal.Truncate(row.Value)
					&& row.ObservedAtUtc >= sinceUtc && row.ObservedAtUtc <= asOfUtc
					&& row.ExpiresAtUtc > nowUtc)
				.OrderBy(row => row.UniverseId).ThenBy(row => row.ObservedAtUtc).ThenBy(row => row.Id)
				.Select(row => new MetricObservation(row.UniverseId, row.ObservedAtUtc, row.Value))
				.ToArrayAsync(cancellationToken);
			var grouped = observations.GroupBy(row => row.UniverseId).ToDictionary(row => row.Key,
				row => (IReadOnlyList<GrowthPoint>)row.Select(point => new GrowthPoint(point.ObservedAtUtc, point.Value)).ToArray());
			foreach (long id in chunk)
			{
				IReadOnlyList<GrowthPoint> points = grouped.TryGetValue(id, out var values) ? values : [];
				MetricGrowth growth = GameGrowthCalculator.Calculate(metric, points, asOfUtc);
				windows[id] = growth.Windows.Single(window => window.Days == days);
			}
		}

		LabelTrendAggregate all = Summarize(ids);
		LabelTrendAggregate unlabeled = Summarize(ids.Where(id => labeledIds.Contains(id) == false));
		var rowsResult = memberships.OrderBy(item => item.Key, StringComparer.Ordinal)
			.Select(item => new LabelTrendRow(item.Key, Summarize(item.Value))).ToArray();
		int overlapping = membershipCounts.Values.Count(count => count > 1);
		await transaction.CommitAsync(cancellationToken);
		return new(labelType, metric, metric == "ccu" ? "concurrent_players" : "count", days,
			asOfUtc, GameGrowthPolicy.Version, MechanicTrendPolicy.Version, MembershipScope,
			"complete", ids.Length, labeledIds.Count, overlapping, all, unlabeled, rowsResult);

		LabelTrendAggregate Summarize(IEnumerable<long> members) =>
			LabelTrendAggregator.Summarize(members.Select(id => windows[id]), metric);
	}

	private static LabelTrendReport CapacityExceeded(string labelType, string metric, int days, DateTime asOfUtc) =>
		new(labelType, metric, metric == "ccu" ? "concurrent_players" : "count", days,
			asOfUtc, GameGrowthPolicy.Version, MechanicTrendPolicy.Version, MembershipScope,
			"capacity_exceeded", null, null, null, null, null, []);

	private sealed record MetricObservation(long UniverseId, DateTime ObservedAtUtc, decimal Value);
}
