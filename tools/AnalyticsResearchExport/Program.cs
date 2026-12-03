using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Tools.AnalyticsResearchExport;

namespace Roblox.Trends.Tools.AnalyticsResearchExport;

public static class ResearchExportProgram
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length is not (5 or 6))
        {
            Console.Error.WriteLine("Usage: <as-of UTC ISO8601 Z> <max carry minutes> <minimum coverage> <minimum quarter coverage> <new output directory> [deadline seconds 1..1800]");
            return 2;
        }
        try
        {
            if (!args[0].EndsWith('Z')) throw new ArgumentException("UTC Z suffix required.");
            DateTime asOf = DateTime.Parse(args[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            var profile = new TemporalCadenceProfile("operator-explicit-research-draft",
                TimeSpan.FromMinutes(double.Parse(args[1], CultureInfo.InvariantCulture)),
                decimal.Parse(args[2], CultureInfo.InvariantCulture), 4, decimal.Parse(args[3], CultureInfo.InvariantCulture));
            int seconds = args.Length == 6 ? int.Parse(args[5], CultureInfo.InvariantCulture) : 300;
            if (seconds is < 1 or > 1800) throw new ArgumentException("Deadline must be 1..1800 seconds.");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            string? offline = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_RESEARCH_INPUT");
            ResearchReadSummary result;
            if (!string.IsNullOrWhiteSpace(offline))
                result = await ResearchExportWriter.ExportAsync((consume, token) => OfflineResearchSource.ReadAsync(offline, asOf,
                    profile.MaximumCarry, consume, token), asOf, profile, args[4], deadline.Token);
            else
            {
                string connection = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_DIAGNOSTIC_CONNECTION")
                    ?? throw new InvalidOperationException("Set a diagnostic connection or offline research input externally.");
                await using var db = new TrendsDbContext(new DbContextOptionsBuilder<TrendsDbContext>().UseNpgsql(connection).Options, TimeProvider.System);
                result = await ResearchExportWriter.ExportAsync(new PostgresAnalyticsResearchReader(db), asOf, profile, args[4], deadline.Token);
            }
            Console.WriteLine($"Exported {result.Games} games / {result.Observations} observations in {result.Pages} bounded pages.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Research export failed ({exception.GetType().Name}); no complete export published.");
            return 1;
        }
    }
}
