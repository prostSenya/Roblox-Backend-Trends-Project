using System.Text.Json;
using System.IO.Compression;
using Roblox.Trends.Infrastructure.Persistence;

namespace Roblox.Trends.Tools.AnalyticsResearchExport;

/// <summary>Local calculation from an operator-produced read-only JSONL snapshot; no database connection.</summary>
public static class OfflineResearchSource
{
    private static readonly JsonSerializerOptions s_json = new() { PropertyNameCaseInsensitive = true };

    public static async Task<ResearchReadSummary> ReadAsync(string inputPath, DateTime asOfUtc, TimeSpan maximumCarry,
        Func<ResearchCatalogGame, CancellationToken, Task> consume, CancellationToken cancellationToken)
    {
        using var file = File.OpenRead(inputPath);
        using Stream decoded = inputPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? new GZipStream(file, CompressionMode.Decompress) : file;
        using var input = new StreamReader(decoded);
        string first = await input.ReadLineAsync(cancellationToken) ?? throw new InvalidDataException("Missing offline manifest.");
        var summary = JsonSerializer.Deserialize<ResearchReadSummary>(first, s_json)
            ?? throw new InvalidDataException("Invalid offline manifest.");
        if (summary.Version != "analytics-research-export-v1" || summary.AsOfUtc != asOfUtc
            || summary.AsOfUtc.Kind != DateTimeKind.Utc || summary.VisibilityUtc.Kind != DateTimeKind.Utc || summary.VisibilityUtc < asOfUtc
            || summary.HistoryStartUtc.Kind != DateTimeKind.Utc || summary.CarryStartUtc.Kind != DateTimeKind.Utc
            || summary.HistoryStartUtc != asOfUtc.AddDays(-14) || summary.CarryStartUtc > summary.HistoryStartUtc - maximumCarry
            || summary.CarryStartUtc < asOfUtc.AddDays(-15) || summary.Games is < 0 or > PostgresAnalyticsResearchReader.MaximumGames
            || summary.Observations < 0)
            throw new InvalidDataException("Offline bounds/version/capacity do not match the explicit export profile.");
        long lastId = 0, count = 0;
        int games = 0;
        while (await input.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length > 64 * 1024 * 1024) throw new InvalidDataException("Offline game record exceeds64MiB.");
            var game = JsonSerializer.Deserialize<ResearchCatalogGame>(line, s_json)
                ?? throw new InvalidDataException("Invalid offline game record.");
            if (game.UniverseId <= lastId || ++games > summary.Games || game.Observations.Count > PostgresAnalyticsResearchReader.MaximumObservationsPerGame)
                throw new InvalidDataException("Offline IDs/order/count/capacity invalid; no truncation permitted.");
            if (new DateTime?[] { game.CreatedAtUtc, game.UpdatedAtUtc, game.MetadataObservedAtUtc,
                game.FirstSeenUtc, game.LastDiscoveredUtc, game.QualificationSnapshotUtc }
                .Any(date => date.HasValue && date.Value.Kind != DateTimeKind.Utc)
                || game.QualificationSnapshotUtc > asOfUtc)
                throw new InvalidDataException("Offline metadata timestamps must be UTC and qualification must not follow as-of.");
            var identities = new HashSet<Guid>();
            foreach (var row in game.Observations)
            {
                if (row.UniverseId != game.UniverseId || !identities.Add(row.Id)
                    || row.ObservedAtUtc.Kind != DateTimeKind.Utc || row.PersistedAtUtc.Kind != DateTimeKind.Utc
                    || row.ObservedAtUtc < summary.CarryStartUtc || row.ObservedAtUtc > asOfUtc || row.PersistedAtUtc > asOfUtc
                    || row.Value < 0 || row.Value != decimal.Truncate(row.Value) || row.DataQuality != "observed"
                    || !((row.MetricKey == "ccu" && row.UnitScale == "concurrent_players") || (row.MetricKey == "visits" && row.UnitScale == "count")))
                    throw new InvalidDataException("Offline observation is duplicate or outside comparable as-of bounds.");
            }
            foreach (var (metric, latest) in new[] { ("ccu", game.LastCcuObservedAtUtc), ("visits", game.LastVisitsObservedAtUtc) })
            {
                if (latest is null) continue;
                DateTime[] timestamps = game.Observations.Where(row => row.MetricKey == metric).Select(row => row.ObservedAtUtc).ToArray();
                if (latest.Value.Kind != DateTimeKind.Utc || latest > asOfUtc
                    || (timestamps.Length > 0 && latest != timestamps.Max())
                    || (timestamps.Length == 0 && latest >= summary.CarryStartUtc))
                    throw new InvalidDataException("Offline latest-observation lineage is inconsistent with bounds/history.");
            }
            count += game.Observations.Count;
            await consume(game, cancellationToken);
            lastId = game.UniverseId;
        }
        if (games != summary.Games || count != summary.Observations)
            throw new InvalidDataException("Offline snapshot is incomplete; expected row counts differ.");
        return summary;
    }
}
