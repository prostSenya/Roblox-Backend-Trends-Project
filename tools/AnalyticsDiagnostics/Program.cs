using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Application.Growth;

if (args.Length is not (5 or 8))
{
    Console.Error.WriteLine("Usage: <comma-separated IDs> <start UTC ISO8601 Z> <as-of UTC ISO8601 Z> <expected cadence minutes> <output.json> [<max carry minutes> <minimum coverage 0..1> <minimum quarter coverage 0..1>]");
    return 2;
}
try
{
    var connection = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_DIAGNOSTIC_CONNECTION")
        ?? throw new InvalidOperationException("Set ROBLOX_TRENDS_DIAGNOSTIC_CONNECTION outside source control.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await using var db = new TrendsDbContext(new DbContextOptionsBuilder<TrendsDbContext>().UseNpgsql(connection).Options, TimeProvider.System);
    DateTime ParseUtc(string value) => value.EndsWith('Z')
        ? DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)
        : throw new ArgumentException("UTC Z suffix required.");
    var report = await new PostgresAnalyticsDiagnostics(db).ReadAsync(
        args[0].Split(',').Select(long.Parse).ToArray(), ParseUtc(args[1]), ParseUtc(args[2]),
        TimeSpan.FromMinutes(double.Parse(args[3], CultureInfo.InvariantCulture)), deadline.Token);
    object result = report;
    if (args.Length == 8)
    {
        var profile = new TemporalCadenceProfile("operator-explicit-draft",
            TimeSpan.FromMinutes(double.Parse(args[5], CultureInfo.InvariantCulture)),
            decimal.Parse(args[6], CultureInfo.InvariantCulture), 4,
            decimal.Parse(args[7], CultureInfo.InvariantCulture));
        var temporal = report.Qualifications.Select(game => new
        {
            game.UniverseId,
            Mean6h = TemporalCcuCalculator.Calculate(report.Observations
                .Where(row => row.UniverseId == game.UniverseId && row.MetricKey == "ccu")
                .Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray(),
                report.AsOfUtc.AddHours(-6), report.AsOfUtc, report.AsOfUtc, profile),
            Comparisons = new[] { TimeSpan.FromHours(24), TimeSpan.FromDays(3), TimeSpan.FromDays(7) }
                .Select(duration => TemporalCcuCalculator.CompareAdjacent(report.Observations
                    .Where(row => row.UniverseId == game.UniverseId && row.MetricKey == "ccu")
                    .Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray(), report.AsOfUtc, duration, profile)).ToArray()
        }).ToArray();
        result = new { Diagnostics = report, Temporal = temporal,
            BoundaryNote = "Export starts at StartUtc without a predecessor; uncovered boundary intervals remain missing. Windows before StartUtc are incomplete." };
    }
    string output = Path.GetFullPath(args[4]);
    string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }), deadline.Token);
        deadline.Token.ThrowIfCancellationRequested();
        File.Move(temporary, output, overwrite: true);
    }
    finally
    {
        if (File.Exists(temporary)) File.Delete(temporary);
    }
    Console.WriteLine($"Exported {report.Observations.Count} retained observations; {report.Qualifications.Count} selected games.");
    return 0;
}
catch (Exception exception)
{
    // Provider exceptions may contain connection details; print only the category.
    Console.Error.WriteLine($"Diagnostics failed ({exception.GetType().Name}); no successful result reported.");
    return 1;
}
