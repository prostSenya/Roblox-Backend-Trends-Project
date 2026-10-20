using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Bounded read-only intersection of accepted/current-evidence mechanics and themes.
/// Uses the existing Task 19 growth policy; no Roblox network access or writes.
/// </summary>
public sealed class PostgresMechanicThemeCombinationReader(TrendsDbContext db)
	: IMechanicThemeCombinationReader
{
	private const int BatchSize = 200;
	private const string MembershipScope = "retained_games_current_accepted_evidence_pairs_not_historical_membership";
	private static readonly TimeSpan HistoryHorizon = TimeSpan.FromDays(15);

	public async Task<MechanicThemeCombinationReport> ReadAsync(string metric, int days,
		DateTime asOfUtc, int limit, CancellationToken cancellationToken)
	{
		if (metric is not ("visits" or "ccu") || !GameGrowthPolicy.PeriodsInDays.Contains(days)
			|| asOfUtc.Kind != DateTimeKind.Utc || limit is < 1 or > MechanicThemeCombinationPolicy.MaximumResults)
		{
			throw new ArgumentException("Invalid mechanic/theme combination query.");
		}

		await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
		var games = await db.Games.AsNoTracking().OrderBy(game => game.UniverseId)
			.Select(game => new GameIdentity(game.UniverseId, game.DeveloperName, game.CreatedAtUtc))
			.Take(MechanicTrendPolicy.MaximumCatalogGames + 1).ToArrayAsync(cancellationToken);
		if (games.Length > MechanicTrendPolicy.MaximumCatalogGames)
		{
			return CapacityExceeded(metric, days, asOfUtc);
		}

		var mechanicMembers = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
		var themeMembers = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
		var gameMechanics = new Dictionary<long, HashSet<string>>();
		var gameThemes = new Dictionary<long, HashSet<string>>();
		int relations = 0;
		foreach (GameIdentity[] chunk in games.Chunk(BatchSize))
		{
			long[] ids = chunk.Select(game => game.UniverseId).ToArray();
			string[] targets = ids.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
			HashSet<long> allowed = ids.ToHashSet();
			var labels = await db.Classifications.AsNoTracking()
				.Where(row => row.TargetKind == "game" && targets.Contains(row.TargetId)
					&& (row.LabelType == "mechanic" || row.LabelType == "theme")
					&& row.Status == "accepted" && row.EvidenceCurrent)
				.Select(row => new { row.TargetId, row.LabelType, row.LabelValue })
				.ToArrayAsync(cancellationToken);

			foreach (var label in labels)
			{
				if (string.IsNullOrWhiteSpace(label.LabelValue)
					|| !long.TryParse(label.TargetId, NumberStyles.None, CultureInfo.InvariantCulture, out long id)
					|| allowed.Contains(id) == false)
				{
					continue;
				}

				bool isMechanic = label.LabelType == "mechanic";
				var membership = isMechanic ? mechanicMembers : themeMembers;
				var byGame = isMechanic ? gameMechanics : gameThemes;
				if (membership.TryGetValue(label.LabelValue, out HashSet<long>? members) == false)
				{
					members = [];
					membership.Add(label.LabelValue, members);
				}
				if (members.Add(id))
				{
					relations++;
					if (byGame.TryGetValue(id, out HashSet<string>? values) == false)
					{
						values = new HashSet<string>(StringComparer.Ordinal);
						byGame.Add(id, values);
					}
					values.Add(label.LabelValue);
				}
				if (relations > MechanicTrendPolicy.MaximumLabelRelations
					|| mechanicMembers.Count > MechanicTrendPolicy.MaximumDistinctLabels
					|| themeMembers.Count > MechanicTrendPolicy.MaximumDistinctLabels)
				{
					return CapacityExceeded(metric, days, asOfUtc);
				}
			}
		}

		var pairs = new Dictionary<(string Mechanic, string Theme), HashSet<long>>();
		foreach (var (id, mechanics) in gameMechanics)
		{
			if (gameThemes.TryGetValue(id, out HashSet<string>? themes) == false)
			{
				continue;
			}
			foreach (string mechanic in mechanics)
			{
				foreach (string theme in themes)
				{
					var key = (Mechanic: mechanic, Theme: theme);
					if (pairs.TryGetValue(key, out HashSet<long>? members) == false)
					{
						members = [];
						pairs.Add(key, members);
						if (pairs.Count > MechanicThemeCombinationPolicy.MaximumPairs)
						{
							return CapacityExceeded(metric, days, asOfUtc);
						}
					}
					members.Add(id);
				}
			}
		}

		var windows = new Dictionary<long, GrowthWindow?>();
		long[] labeledIds = gameMechanics.Keys.Concat(gameThemes.Keys).Distinct().Order().ToArray();
		DateTime since = asOfUtc - HistoryHorizon;
		DateTime retentionNow = db.RetentionNowUtc;
		foreach (long[] chunk in labeledIds.Chunk(BatchSize))
		{
			var observations = await db.GameObservations.AsNoTracking()
				.Where(row => chunk.Contains(row.UniverseId) && row.SourceId == "roblox"
					&& row.EntityKind == "game" && row.MetricKey == metric
					&& row.UnitScale == (metric == "ccu" ? "concurrent_players" : "count")
					&& row.DataQuality == "observed" && row.Region == null && row.Language == null
					&& row.WindowStartUtc == row.ObservedAtUtc && row.WindowEndUtc == row.ObservedAtUtc
					&& row.Value >= 0 && row.Value == decimal.Truncate(row.Value)
					&& row.ObservedAtUtc >= since && row.ObservedAtUtc <= asOfUtc
					&& row.ExpiresAtUtc > retentionNow)
				.OrderBy(row => row.UniverseId).ThenBy(row => row.ObservedAtUtc).ThenBy(row => row.Id)
				.Select(row => new MetricObservation(row.UniverseId, row.ObservedAtUtc, row.Value))
				.ToArrayAsync(cancellationToken);
			var grouped = observations.GroupBy(row => row.UniverseId)
				.ToDictionary(group => group.Key, group => (IReadOnlyList<GrowthPoint>)group
					.Select(point => new GrowthPoint(point.ObservedAtUtc, point.Value)).ToArray());
			foreach (long id in chunk)
			{
				IReadOnlyList<GrowthPoint> history = grouped.TryGetValue(id, out var points) ? points : [];
				windows[id] = GameGrowthCalculator.Calculate(metric, history, asOfUtc)
					.Windows.Single(window => window.Days == days);
			}
		}

		var identity = games.ToDictionary(game => game.UniverseId);
		MechanicThemeGame[] ForIds(IEnumerable<long> ids) => ids.Select(id =>
			new MechanicThemeGame(id, identity[id].DeveloperName, identity[id].CreatedAtUtc, windows[id])).ToArray();
		MechanicThemeCombination[] evaluated = pairs
			.Select(pair => MechanicThemeCombinationEvaluator.Evaluate(
				new MechanicThemePairInput(pair.Key.Mechanic, pair.Key.Theme,
					ForIds(pair.Value),
					ForIds(mechanicMembers[pair.Key.Mechanic].Except(pair.Value)),
					ForIds(themeMembers[pair.Key.Theme].Except(pair.Value))), metric, asOfUtc))
			.OrderBy(item => StatusRank(item.Status))
			.ThenByDescending(item => item.Joint.RisingGames)
			.ThenByDescending(item => item.RecentGames)
			.ThenBy(item => item.Mechanic, StringComparer.Ordinal)
			.ThenBy(item => item.Theme, StringComparer.Ordinal)
			.ToArray();

		await transaction.CommitAsync(cancellationToken);
		return new MechanicThemeCombinationReport("complete", metric,
			metric == "ccu" ? "concurrent_players" : "count", days, asOfUtc,
			MechanicThemeCombinationPolicy.Version, GameGrowthPolicy.Version,
			MembershipScope, games.Length, gameMechanics.Keys.Intersect(gameThemes.Keys).Count(),
			evaluated.Length, Math.Min(limit, evaluated.Length), evaluated.Length > limit,
			evaluated.Take(limit).ToArray(),
			["current_accepted_evidence_not_historic_membership", "overlapping_pairs_not_additive",
			 "baselines_exclude_joint_cohort", "not_a_forecast_or_opportunity_score",
			 "unverified_source_scope_and_classifier_accuracy"]);
	}

	private static int StatusRank(string status) => status == "research_candidate" ? 0
		: status == "watch" ? 1 : status == "no_signal" ? 2 : 3;

	private static MechanicThemeCombinationReport CapacityExceeded(string metric, int days, DateTime asOfUtc) =>
		new("capacity_exceeded", metric, metric == "ccu" ? "concurrent_players" : "count",
			days, asOfUtc, MechanicThemeCombinationPolicy.Version, GameGrowthPolicy.Version,
			MembershipScope, null, null, 0, 0, false, [],
			["scope_exceeded_limits_no_partial_ranking"]);

	private sealed record GameIdentity(long UniverseId, string? DeveloperName, DateTime? CreatedAtUtc);
	private sealed record MetricObservation(long UniverseId, DateTime ObservedAtUtc, decimal Value);
}
