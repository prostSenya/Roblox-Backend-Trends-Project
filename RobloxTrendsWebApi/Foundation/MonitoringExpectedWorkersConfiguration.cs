using System.Globalization;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Foundation;

/// <summary>Read-only operator declarations for the local API process. These are NOT
/// launcher attestations; no inferred process death, ownership or mandatory alerts.</summary>
public static class MonitoringExpectedWorkersConfiguration
{
    public static MonitoringExpectedWorkersPolicy Read(IConfiguration config)
    {
        var items = new List<ExpectedWorkerDeclaration>();
        foreach (IConfigurationSection entry in config.GetSection("Monitoring:ExpectedWorkers").GetChildren())
        {
            string? role = entry["Role"];
            string? source = entry["SourceId"];
            string? expires = entry["ExpiresAtUtc"];
            if (role is not ("collection" or "scheduler" or "cleanup" or "analysis" or "export") ||
                (role != "collection" && source is not null) ||
                (source is not null && (source.Length is < 1 or > 128 ||
                    !source.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))) ||
                expires is null ||
                !DateTime.TryParse(expires, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date) ||
                date.Kind != DateTimeKind.Utc || date <= DateTime.UtcNow ||
                date > DateTime.UtcNow.AddDays(7))
                throw new InvalidOperationException("Invalid or expired Monitoring:ExpectedWorkers declaration.");
            items.Add(new ExpectedWorkerDeclaration(role, source, date));
        }
        if (items.Count > 20 || items.Select(x => (x.Role, x.SourceId))
            .Distinct().Count() != items.Count)
            throw new InvalidOperationException("Expected worker declarations must be unique and limited to 20.");
        return new MonitoringExpectedWorkersPolicy(items);
    }
}
