using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Bounded read-only reconstruction from retained observations. Historical classification
/// state cannot be reconstructed: membership is explicitly current accepted evidence.
/// </summary>
public sealed class PostgresEarlyTrendSignalReader(TrendsDbContext db) : IEarlyTrendSignalReader
{
    private const int BatchSize = 200;
    private static readonly TimeSpan HistoryHorizon = TimeSpan.FromDays(18);
    private const string MembershipScope = "current_retained_accepted_labels_not_historical_asof";
    private const string HistoryMethod = "three_daily_reconstructions_from_retained_observations";

    public async Task<EarlySignalReport> ReadAsync(string labelType, string metric, int days,
        DateTime asOfUtc, CancellationToken cancellationToken)
    {
        if (labelType is not ("mechanic" or "theme") || metric is not ("ccu" or "visits")
            || !GameGrowthPolicy.PeriodsInDays.Contains(days) || asOfUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Invalid early-trend request.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var games = await db.Games.AsNoTracking().OrderBy(row => row.UniverseId)
            .Select(row => new GameIdentity(row.UniverseId, row.DeveloperName, row.CreatedAtUtc))
            .Take(EarlyTrendSignalPolicy.MaximumReadGames + 1).ToArrayAsync(cancellationToken);
        if (games.Length > EarlyTrendSignalPolicy.MaximumReadGames)
            return CapacityExceeded(labelType, metric, days, asOfUtc);

        var membersByLabel = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
        var ids = games.Select(game => game.UniverseId).ToArray();
        int relations = 0;
        foreach (long[] chunk in ids.Chunk(BatchSize))
        {
            string[] targets = chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
            HashSet<long> chunkIds = chunk.ToHashSet();
            var labels = await db.Classifications.AsNoTracking()
                .Where(row => row.TargetKind == "game" && row.LabelType == labelType
                    && row.Status == "accepted" && row.EvidenceCurrent && targets.Contains(row.TargetId))
                .Select(row => new { row.TargetId, row.LabelValue }).ToArrayAsync(cancellationToken);
            foreach (var label in labels)
            {
                if (string.IsNullOrWhiteSpace(label.LabelValue)
                    || !long.TryParse(label.TargetId, NumberStyles.None, CultureInfo.InvariantCulture, out long id)
                    || !chunkIds.Contains(id)) continue;
                if (!membersByLabel.TryGetValue(label.LabelValue, out HashSet<long>? members))
                {
                    members = [];
                    membersByLabel.Add(label.LabelValue, members);
                }
                if (members.Add(id)) relations++;
                if (relations > EarlyTrendSignalPolicy.MaximumRelations
                    || membersByLabel.Count > EarlyTrendSignalPolicy.MaximumLabels)
                    return CapacityExceeded(labelType, metric, days, asOfUtc);
            }
        }

        HashSet<long> labeledIds = membersByLabel.Values.SelectMany(group => group).ToHashSet();
        var identity = games.Where(game => labeledIds.Contains(game.UniverseId))
            .ToDictionary(game => game.UniverseId);
        var evaluated = new Dictionary<long, EarlySignalGame>(labeledIds.Count);
        DateTime nowUtc = db.RetentionNowUtc;
        DateTime sinceUtc = asOfUtc - HistoryHorizon;
        foreach (long[] chunk in labeledIds.Order().Chunk(BatchSize))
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
            var history = observations.GroupBy(row => row.UniverseId).ToDictionary(group => group.Key,
                group => (IReadOnlyList<GrowthPoint>)group.Select(point => new GrowthPoint(point.ObservedAtUtc, point.Value)).ToArray());
            foreach (long id in chunk)
            {
                IReadOnlyList<GrowthPoint> points = history.TryGetValue(id, out var values) ? values : [];
                var windows = new GrowthWindow[EarlyTrendSignalPolicy.HistorySnapshots];
                for (int i = 0; i < windows.Length; i++)
                {
                    DateTime anchor = asOfUtc.AddDays(i - (windows.Length - 1));
                    windows[i] = GameGrowthCalculator.Calculate(metric, points, anchor)
                        .Windows.Single(window => window.Days == days);
                }
                GameIdentity game = identity[id];
                evaluated[id] = new EarlySignalGame(id, game.DeveloperName, game.CreatedAtUtc, windows);
            }
        }

        var signals = membersByLabel.OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => EarlyTrendSignalEvaluator.Evaluate(group.Key, metric, days, asOfUtc,
                group.Value.Order().Select(id => evaluated[id]).ToArray()))
            .OrderByDescending(row => row.CurrentStatus == "emerging_candidate")
            .ThenByDescending(row => row.CurrentStatus == "watch")
            .ThenByDescending(row => row.History[^1].RisingGames)
            .ThenBy(row => row.Label, StringComparer.Ordinal).ToArray();
        await transaction.CommitAsync(cancellationToken);
        return new EarlySignalReport("complete", labelType, metric, metric == "ccu" ? "concurrent_players" : "count", days, asOfUtc,
            EarlyTrendSignalPolicy.Version, GameGrowthPolicy.Version, MembershipScope,
            HistoryMethod, games.Length, labeledIds.Count, signals);
    }

    private static EarlySignalReport CapacityExceeded(string labelType, string metric, int days, DateTime asOfUtc) =>
        new("capacity_exceeded", labelType, metric, metric == "ccu" ? "concurrent_players" : "count", days, asOfUtc,
            EarlyTrendSignalPolicy.Version, GameGrowthPolicy.Version, MembershipScope,
            HistoryMethod, null, null, []);

    private sealed record GameIdentity(long UniverseId, string? DeveloperName, DateTime? CreatedAtUtc);
    private sealed record MetricObservation(long UniverseId, DateTime ObservedAtUtc, decimal Value);
}
