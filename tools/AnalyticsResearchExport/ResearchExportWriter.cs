using System.Globalization;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Infrastructure.Persistence;

namespace Roblox.Trends.Tools.AnalyticsResearchExport;

public static class ResearchExportWriter
{
    private static readonly (string Name, TimeSpan Duration)[] s_windows =
        [("6h", TimeSpan.FromHours(6)), ("24h", TimeSpan.FromHours(24)), ("3d", TimeSpan.FromDays(3)), ("7d", TimeSpan.FromDays(7))];

    public static async Task<ResearchReadSummary> ExportAsync(PostgresAnalyticsResearchReader reader,
        DateTime asOfUtc, TemporalCadenceProfile profile, string destination, CancellationToken cancellationToken)
        => await ExportAsync((consume, token) => reader.ReadAsync(asOfUtc, profile.MaximumCarry, consume, token),
            asOfUtc, profile, destination, cancellationToken);

    public static async Task<ResearchReadSummary> ExportAsync(
        Func<Func<ResearchCatalogGame, CancellationToken, Task>, CancellationToken, Task<ResearchReadSummary>> source,
        DateTime asOfUtc, TemporalCadenceProfile profile, string destination, CancellationToken cancellationToken)
    {
        // Validate explicit research thresholds through the existing calculator; never invent an operational profile.
        _ = TemporalCcuCalculator.Calculate([], asOfUtc.AddHours(-6), asOfUtc, asOfUtc, profile);
        string target = Path.GetFullPath(destination);
        if (Directory.Exists(target) || File.Exists(target))
            throw new IOException("Export destination already exists; choose a new directory.");
        string parent = Path.GetDirectoryName(target) ?? throw new ArgumentException("A child output directory is required.");
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("Output parent directory must exist.");
        string temporary = Path.Combine(parent, ".analytics-research-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        bool published = false;
        try
        {
            ResearchReadSummary summary;
            long thematicRows = 0;
            int thematicGames = 0;
            await using (var catalog = new StreamWriter(Path.Combine(temporary, "games-analytics.csv"), false, new UTF8Encoding(true)))
            await using (var raw = new StreamWriter(Path.Combine(temporary, "cleaning-christmas-history.csv"), false, new UTF8Encoding(true)))
            {
                await catalog.WriteLineAsync(string.Join(',', Headers().Select(CsvCell)));
                await raw.WriteLineAsync("UniverseId,GameName,ObservedAtUtc,MetricKey,Value,UnitScale,DataQuality,PersistedAtUtc,AdapterVersion,ObservationId,MatchedThemes,SelectionProvenance,AsOfUtc");
                summary = await source(async (game, token) =>
                {
                    await catalog.WriteLineAsync(string.Join(',', Values(game, asOfUtc, profile).Select(CsvCell)).AsMemory(), token);
                    var selection = SelectThemes(game);
                    if (selection.Themes.Length == 0) return;
                    thematicGames++;
                    foreach (var observation in game.Observations.Where(row => row.ObservedAtUtc >= asOfUtc.AddDays(-14)))
                    {
                        string?[] row = [Text(game.UniverseId), game.Name, Text(observation.ObservedAtUtc), observation.MetricKey,
                            Text(observation.Value), observation.UnitScale, observation.DataQuality, Text(observation.PersistedAtUtc),
                            observation.AdapterVersion, Text(observation.Id), string.Join(';', selection.Themes),
                            string.Join(';', selection.Provenance), Text(asOfUtc)];
                        await raw.WriteLineAsync(string.Join(',', row.Select(CsvCell)).AsMemory(), token);
                        thematicRows++;
                    }
                }, cancellationToken);
                await catalog.FlushAsync(cancellationToken);
                await raw.FlushAsync(cancellationToken);
            }
            var manifest = new
            {
                Summary = summary, TemporalPolicyVersion = TemporalCcuCalculator.Version, Profile = profile,
                Calibrated = false, ThematicGames = thematicGames, ThematicRows = thematicRows,
                CsvEncoding = "UTF-8 BOM; invariant decimals; UTC ISO8601; blank nulls; RFC4180 quoting; formula escaping",
                CurrentCcuFreshness = "latest comparable CCU timestamp; unique value; age<=explicit maximum carry",
                MissingMetadata = "blank; current retained metadata snapshot, not historical reconstruction",
                ModeScope = "stored candidate-monitor mode; no eligibility override; missing remains blank",
                QualificationScope = "latest retained persisted<=asof snapshot with catalog broad observation freshness gates; stored mode reason separate",
                ThematicSelection = "accepted current mechanic/theme labels OR name/description keyword heuristic; selection provenance is not an accepted classification",
                ThematicKeywords = new { Cleaning = new[] { "clean", "sweep" }, Christmas = new[] { "christmas", "xmas" }, Winter = new[] { "winter", "snow" } },
                ObservationScope = "source-comparable retained Roblox CCU/Visits; 14d plus bounded carry read, thematic raw CSV clipped to14d; conflicts kept",
                CoverageScope = "time-weighted covered duration, quality-gated MeanCcu; preliminary ObservedTimeMean separate; missing is not zero",
                VisitsScope = "TASK106 exact-boundary counter policy; asynchronous samples yield unavailable, no interpolation",
                Plans = "plain EXPLAIN FORMAT JSON only; no ANALYZE; no production performance claim"
            };
            await File.WriteAllTextAsync(Path.Combine(temporary, "metadata.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(temporary, target);
            published = true;
            return summary;
        }
        finally
        {
            if (!published && Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    public static IEnumerable<string> Headers()
    {
        foreach (string name in new[] { "UniverseId", "RootPlaceId", "Name", "Description", "Genre", "CreatorId", "CreatorType", "DeveloperName", "CreatedAtUtc", "UpdatedAtUtc", "MetadataObservedAtUtc", "FirstSeenUtc", "LastDiscoveredUtc", "CensusSources", "AcceptedLabels", "CurrentCCU", "CurrentObservedAtUtc", "CurrentAgeSeconds", "CurrentStatus", "CurrentReason", "Mode", "Qualification", "QualificationReason", "StoredMonitoringReason", "QualificationPolicyVersion", "QualificationSnapshotUtc", "AsOfUtc", "TemporalPolicyVersion", "Profile", "MaximumCarrySeconds", "MinimumCoverage", "MinimumQuarterCoverage", "CCUObservationCount", "VisitsObservationCount", "LatestCCUObservationUtc", "LatestVisitsObservationUtc" }) yield return name;
        foreach (var (name, _) in s_windows)
            foreach (string metric in new[] { "MeanCcu", "ObservedTimeMeanCcu", "MeanGrowthPercent", "MeanGrowthAbsolute", "Coverage", "PreviousCoverage", "SampleCount", "CoveredSeconds", "LongestGapSeconds", "WindowStartUtc", "WindowEndUtc", "Status", "Reason", "GrowthReason", "VisitsPerDay", "VisitsStatus", "VisitsReason", "VisitsSampleCount", "PreviousStatus", "PreviousReason", "PreviousSampleCount", "PreviousWindowStartUtc", "PreviousWindowEndUtc" })
                yield return metric + name;
        foreach (string name in new[] { "Coverage14d", "Status14d", "Reason14d", "SampleCount14d" }) yield return name;
    }

    public static IEnumerable<string?> Values(ResearchCatalogGame game, DateTime asOfUtc, TemporalCadenceProfile profile)
    {
        GrowthPoint[] ccu = game.Observations.Where(row => row.MetricKey == "ccu").Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray();
        GrowthPoint[] visits = game.Observations.Where(row => row.MetricKey == "visits").Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray();
        DateTime? latest = ccu.Length == 0 ? game.LastCcuObservedAtUtc : ccu.Max(point => point.ObservedAtUtc);
        decimal[] currentValues = ccu.Where(point => point.ObservedAtUtc == latest).Select(point => point.Value).Distinct().ToArray();
        decimal? age = latest is null ? null : (decimal)(asOfUtc - latest.Value).Ticks / TimeSpan.TicksPerSecond;
        string? currentReason = latest is null ? "missing_observation"
            : asOfUtc - latest.Value > profile.MaximumCarry ? "stale_observation"
            : currentValues.Length == 0 ? "latest_value_missing" : currentValues.Length != 1 ? "conflicting_observations" : null;
        object?[] fixedValues = [game.UniverseId, game.RootPlaceId, game.Name, game.Description, game.Genre,
            game.CreatorId, game.CreatorType, game.DeveloperName, game.CreatedAtUtc, game.UpdatedAtUtc, game.MetadataObservedAtUtc,
            game.FirstSeenUtc, game.LastDiscoveredUtc, string.Join(';', game.CensusSources), string.Join(';', game.AcceptedLabels),
            currentReason is null ? currentValues.Single() : null, latest, age,
            currentReason is null ? "complete" : "unavailable", currentReason, game.Mode, game.Qualification,
            game.QualificationReason, game.StoredMonitoringReason, game.QualificationPolicyVersion, game.QualificationSnapshotUtc,
            asOfUtc, TemporalCcuCalculator.Version, profile.Name, (decimal)profile.MaximumCarry.Ticks / TimeSpan.TicksPerSecond,
            profile.MinimumCoverage, profile.MinimumPartCoverage, ccu.Length, visits.Length, game.LastCcuObservedAtUtc ?? latest,
            game.LastVisitsObservedAtUtc ?? (visits.Length == 0 ? null : visits.Max(point => point.ObservedAtUtc))];
        foreach (var value in fixedValues) yield return Text(value);
        foreach (var (_, duration) in s_windows)
        {
            var comparison = TemporalCcuCalculator.CompareAdjacent(ccu, asOfUtc, duration, profile);
            var window = comparison.Current;
            var counter = TemporalVisitsCalculator.Calculate(visits, asOfUtc - duration, asOfUtc, asOfUtc, profile);
            object?[] values = [window.MeanForTrend, window.ObservedTimeMean, comparison.MeanGrowthPercent, comparison.MeanDeltaCcu,
                window.Coverage, comparison.Previous.Coverage, window.SampleCount, window.CoveredSeconds, window.LongestGapSeconds,
                window.StartUtc, window.EndUtc, window.Status, window.Reason, comparison.UnavailableReason,
                counter.VisitsPerDay, counter.Status, counter.Reason, counter.SampleCount,
                comparison.Previous.Status, comparison.Previous.Reason, comparison.Previous.SampleCount,
                comparison.Previous.StartUtc, comparison.Previous.EndUtc];
            foreach (var value in values) yield return Text(value);
        }
        var fourteen = TemporalCcuCalculator.Calculate(ccu, asOfUtc.AddDays(-14), asOfUtc, asOfUtc, profile);
        foreach (var value in new object?[] { fourteen.Coverage, fourteen.Status, fourteen.Reason, fourteen.SampleCount }) yield return Text(value);
    }

    public static (string[] Themes, string[] Provenance) SelectThemes(ResearchCatalogGame game)
    {
        var themes = new List<string>();
        var evidence = new List<string>();
        foreach (var (theme, words) in new[] { ("cleaning", new[] { "clean", "sweep" }), ("christmas", new[] { "christmas", "xmas" }), ("winter", new[] { "winter", "snow" }) })
        {
            bool matched = false;
            foreach (string label in game.AcceptedLabels.Where(label => words.Any(word => label.Contains(word, StringComparison.OrdinalIgnoreCase))))
            { evidence.Add("accepted_current_label:" + label); matched = true; }
            foreach (string word in words)
                if ((game.Name ?? "").Contains(word, StringComparison.OrdinalIgnoreCase)
                    || (game.Description ?? "").Contains(word, StringComparison.OrdinalIgnoreCase))
                { evidence.Add("keyword_heuristic:" + word); matched = true; }
            if (matched) themes.Add(theme);
        }
        return (themes.ToArray(), evidence.Distinct().ToArray());
    }

    public static string CsvCell(string? value)
    {
        value ??= "";
        string probe = value.TrimStart();
        bool numeric = decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out _);
        if (!numeric && probe.Length > 0 && (probe[0] is '=' or '+' or '-' or '@' || value[0] is '\t' or '\r' or '\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string? Text(object? value) => value switch
    {
        null => null,
        DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}
