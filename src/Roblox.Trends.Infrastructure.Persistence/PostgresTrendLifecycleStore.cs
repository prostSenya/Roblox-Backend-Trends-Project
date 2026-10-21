using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Append-once daily captures from explicit calls or opt-in scheduling. Read endpoints never create captures.</summary>
public sealed class PostgresTrendLifecycleStore(
    TrendsDbContext db, IEarlyTrendSignalReader signalReader, TimeProvider clock) : ITrendLifecycleStore
{
    public async Task<TrendLifecycleCaptureResult> CaptureAsync(string labelType, string metric, int days,
        CancellationToken cancellationToken)
    {
        Validate(labelType, metric, days);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime day = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc);
        bool exists = await db.TrendLifecycleCaptures.AsNoTracking().AnyAsync(row =>
            row.DayUtc == day && row.LabelType == labelType && row.Metric == metric && row.Days == days,
            cancellationToken);
        if (exists) return new TrendLifecycleCaptureResult("already_captured", day, 0, null);

        EarlySignalReport report = await signalReader.ReadAsync(labelType, metric, days, now, cancellationToken);
        if (report.Status != "complete")
            return new TrendLifecycleCaptureResult("not_captured", day, 0, report.Status);
        TrendLifecycleCapture capture = TrendLifecycleEvaluator.FromEarlySignalReport(report);
        string json = JsonSerializer.Serialize(capture);
        if (Encoding.UTF8.GetByteCount(json) > TrendLifecyclePolicy.MaximumCaptureBytes)
            return new TrendLifecycleCaptureResult("not_captured", day, capture.Labels.Count, "payload_too_large");

        var row = new TrendLifecycleCaptureRow
        {
            Id = Guid.NewGuid(), DayUtc = day, SampledAtUtc = now, LabelType = labelType,
            Metric = metric, Days = days, PolicyVersion = TrendLifecyclePolicy.Version,
            ContentJson = json, PersistedAtUtc = now, ExpiresAtUtc = now.AddDays(45)
        };
        db.TrendLifecycleCaptures.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(row).State = EntityState.Detached;
            return new TrendLifecycleCaptureResult("already_captured", day, 0, null);
        }
        return new TrendLifecycleCaptureResult("captured", day, capture.Labels.Count, null);
    }

    public async Task<TrendLifecycleReport> ReadAsync(string labelType, string metric, int days,
        int historyDays, CancellationToken cancellationToken)
    {
        Validate(labelType, metric, days);
        if (historyDays is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays)
            throw new ArgumentOutOfRangeException(nameof(historyDays));
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime since = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc).AddDays(1 - historyDays);
        var rows = await db.TrendLifecycleCaptures.AsNoTracking()
            .Where(row => row.LabelType == labelType && row.Metric == metric && row.Days == days
                && row.DayUtc >= since && row.ExpiresAtUtc > now)
            .OrderBy(row => row.DayUtc)
            .Select(row => row.ContentJson)
            .Take(TrendLifecyclePolicy.MaximumHistoryDays)
            .ToArrayAsync(cancellationToken);
        var captures = rows.Select(json => JsonSerializer.Deserialize<TrendLifecycleCapture>(json)
            ?? throw new InvalidOperationException("Invalid lifecycle capture JSON.")).ToArray();
        return TrendLifecycleEvaluator.Build(labelType, metric, days, historyDays, now, captures);
    }

    private static void Validate(string labelType, string metric, int days)
    {
        if (labelType is not ("mechanic" or "theme") || metric is not ("visits" or "ccu")
            || !GameGrowthPolicy.PeriodsInDays.Contains(days))
            throw new ArgumentException("Expected mechanic|theme, visits|ccu and days 1|3|7.");
    }
}
