using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Charts-only bootstrap. Every invocation is serialized by a PostgreSQL transaction-level
/// advisory lock; measurements are enqueued once per Universe ID per UTC six-hour slot.
/// A missing game in an Explore slice is NOT evidence of absence, so it remains tracked.
/// </summary>
public sealed class PostgresChartsMonitoring(TrendsDbContext db, IJobQueue queue, TimeProvider clock,
    IObservationDeadlineStore deadlines)
    : IChartsMonitoringScheduler, IChartsMonitoringReader
{
    public const string PolicyVersion = "charts-six-hour-v1";
    public const int MaximumTrackedGames = 1000;
    private const int SnapshotRotationDays = 30;
    private const long SchedulerLockKey = 1800062026L;
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Task<ChartsScheduleOutcome> RunOnceAsync(CancellationToken cancellationToken) =>
        RunOnceAsync(true, true, cancellationToken);

    public async Task<ChartsScheduleOutcome> RunOnceAsync(bool enableDiscovery, bool enableMeasurements,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using (var advisory = await PostgresCommands.CreateAsync(db,
            "SELECT pg_try_advisory_xact_lock(@key)", cancellationToken, ("key", SchedulerLockKey)))
        {
            if (await advisory.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return new ChartsScheduleOutcome(0, 0, false, 0, false);
            }
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime discoverySlot = UtcDay(now);
        if (enableDiscovery)
        {
        Guid discoveryJobId = StableId($"{PolicyVersion}:discovery:{discoverySlot:O}");
        await queue.EnqueueAsync(new JobRequest(RobloxDiscoveryJobs.JobType, RobloxDiscoveryJobs.Payload,
            "roblox", JobId: discoveryJobId), cancellationToken);
        Guid genreDiscoveryJobId = StableId($"{PolicyVersion}:genre-discovery:{discoverySlot:O}");
        await queue.EnqueueAsync(new JobRequest(RobloxDiscoveryJobs.GenreJobType, RobloxDiscoveryJobs.GenrePayload,
            "roblox", JobId: genreDiscoveryJobId), cancellationToken);
        }

        // Only completed legacy two-chart runs qualify as monitor membership input.
        // Genre/Search/Recommendations never enroll into 18/A implicitly.
        var runRow = await (from discoveryRun in db.RobloxDiscoveryRuns.AsNoTracking()
            join job in db.Jobs.AsNoTracking() on discoveryRun.Id equals job.JobId
            where job.JobType == RobloxDiscoveryJobs.JobType && job.Status == "completed"
            orderby discoveryRun.CompletedAtUtc descending, discoveryRun.Id
            select new { discoveryRun.Id, discoveryRun.ContentJson }).FirstOrDefaultAsync(cancellationToken);

        RobloxDiscoveryRunDto? run = runRow is null ? null : JsonSerializer.Deserialize<RobloxDiscoveryRunDto>(runRow.ContentJson, s_json);
        var appearances = new Dictionary<long, (DateTime? Top, DateTime? Up)>();
        if (run is { PlanVersion: null })
        {
            foreach (var chart in run.Charts)
            {
                if (chart.SortId is not ("top-trending" or "up-and-coming") || chart.Status == "unavailable") continue;
                DateTime observed = chart.FetchedAtUtc ?? run.CompletedAtUtc;
                foreach (var item in chart.Games)
                {
                    if (item.UniverseId <= 0) continue;
                    appearances.TryGetValue(item.UniverseId, out var previous);
                    appearances[item.UniverseId] = chart.SortId == "top-trending"
                        ? (MaxUtc(previous.Top, observed), previous.Up)
                        : (previous.Top, MaxUtc(previous.Up, observed));
                }
            }
        }

        var previousSnapshots = await LoadLatestSnapshotsAsync(cancellationToken);
        bool capacityReached = previousSnapshots.Count + appearances.Keys.Count(id => !previousSnapshots.ContainsKey(id)) > MaximumTrackedGames;
        foreach (var (id, observed) in appearances.OrderBy(pair => pair.Key))
        {
            if (!previousSnapshots.TryGetValue(id, out var previous) && previousSnapshots.Count >= MaximumTrackedGames) break;
            var top = MaxUtc(previous?.LastTopSeenAtUtc, observed.Top);
            var up = MaxUtc(previous?.LastUpSeenAtUtc, observed.Up);
            if (previous is not null && previous.LastTopSeenAtUtc == top && previous.LastUpSeenAtUtc == up
                && now - previous.PersistedAtUtc < TimeSpan.FromDays(SnapshotRotationDays)) continue;
            await WriteSnapshotAsync(id, top, up, previous?.FirstTrackedAtUtc ?? now, now, cancellationToken);
            previousSnapshots[id] = new TrackingSnapshot(id, top, up, previous?.FirstTrackedAtUtc ?? now, now);
        }
        // Rotate metadata as a NEW retained row. Never extend the TTL of an older row.
        // The observation rows have independent expiry and no FK to these snapshots.
        foreach (var (id, snapshot) in previousSnapshots.ToArray())
        {
            if (now - snapshot.PersistedAtUtc < TimeSpan.FromDays(SnapshotRotationDays)) continue;
            await WriteSnapshotAsync(id, snapshot.LastTopSeenAtUtc, snapshot.LastUpSeenAtUtc,
                snapshot.FirstTrackedAtUtc, now, cancellationToken);
            previousSnapshots[id] = snapshot with { PersistedAtUtc = now };
        }

        DateTime measurementSlot = UtcSixHourSlot(now);
        var requests = previousSnapshots.Keys.Order().Take(MaximumTrackedGames).Select(id => new
        {
            UniverseId = id,
            JobId = StableId($"{PolicyVersion}:collection:{measurementSlot:O}:{id}")
        }).ToArray();
        var existing = new HashSet<Guid>();
        if (requests.Length > 0)
        {
            await using var select = await PostgresCommands.CreateAsync(db,
                "SELECT job_id FROM jobs WHERE job_id = ANY(@ids)", cancellationToken,
                ("ids", requests.Select(request => request.JobId).ToArray()));
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) existing.Add(reader.GetGuid(0));
        }
        int enqueued = 0;
        foreach (var request in requests)
        {
            if (!enableMeasurements) break;
            if (existing.Contains(request.JobId)) continue;
            await queue.EnqueueAsync(new JobRequest("collection",
                JsonSerializer.Serialize(new CollectionJobPayload(request.UniverseId), s_json),
                "roblox", JobId: request.JobId), cancellationToken);
            await deadlines.RecordScheduledAsync(request.JobId, request.UniverseId, "charts", cancellationToken);
            enqueued++;
        }
        await transaction.CommitAsync(cancellationToken);
        int uncertain = previousSnapshots.Values.Count(snapshot =>
            now - (MaxUtc(snapshot.LastTopSeenAtUtc, snapshot.LastUpSeenAtUtc) ?? snapshot.FirstTrackedAtUtc) >= TimeSpan.FromDays(14));
        return new ChartsScheduleOutcome(previousSnapshots.Count, enqueued, enableDiscovery,
            uncertain, capacityReached || previousSnapshots.Count > MaximumTrackedGames);
    }

    public async Task<ChartsMonitoringStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        var state = await LoadLatestSnapshotsAsync(cancellationToken);
        DateTime measurementSlot = UtcSixHourSlot(now);
        DateTime discoverySlot = UtcDay(now);
        var lastRun = await (from run in db.RobloxDiscoveryRuns.AsNoTracking()
            join job in db.Jobs.AsNoTracking() on run.Id equals job.JobId
            where job.JobType == RobloxDiscoveryJobs.JobType && job.Status == "completed"
            orderby run.CompletedAtUtc descending, run.Id
            select new { run.CompletedAtUtc, run.Status }).FirstOrDefaultAsync(cancellationToken);
        DateTime? lastSuccess = await db.Jobs.AsNoTracking()
            .Where(job => job.JobType == "collection" && job.SourceId == "roblox" && job.Status == "completed")
            .MaxAsync(job => (DateTime?)job.FinishedAtUtc, cancellationToken);
        int pending = await db.Jobs.AsNoTracking().CountAsync(job => job.JobType == "collection"
            && job.SourceId == "roblox" && (job.Status == "queued" || job.Status == "running"), cancellationToken);
        int failed = await db.Jobs.AsNoTracking().CountAsync(job => job.JobType == "collection"
            && job.SourceId == "roblox" && job.Status == "failed", cancellationToken);
        int uncertain = state.Values.Count(snapshot =>
            now - (MaxUtc(snapshot.LastTopSeenAtUtc, snapshot.LastUpSeenAtUtc) ?? snapshot.FirstTrackedAtUtc) >= TimeSpan.FromDays(14));
        return new ChartsMonitoringStatus(PolicyVersion, now, measurementSlot, measurementSlot.AddHours(6),
            discoverySlot, discoverySlot.AddDays(1), state.Count, uncertain, pending, failed,
            lastSuccess, lastRun?.CompletedAtUtc, lastRun?.Status, state.Count >= MaximumTrackedGames);
    }

    private async Task<Dictionary<long, TrackingSnapshot>> LoadLatestSnapshotsAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<long, TrackingSnapshot>();
        await using var command = await PostgresCommands.CreateAsync(db, """
            SELECT DISTINCT ON (universe_id) universe_id, last_top_seen_at_utc, last_up_seen_at_utc,
                first_tracked_at_utc, persisted_at_utc
            FROM roblox_chart_tracking_snapshots
            WHERE expires_at_utc > statement_timestamp()
            ORDER BY universe_id, persisted_at_utc DESC, id DESC
            LIMIT 1001
            """, cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            long id = reader.GetInt64(0);
            result.Add(id, new TrackingSnapshot(id, reader.IsDBNull(1) ? null : reader.GetDateTime(1),
                reader.IsDBNull(2) ? null : reader.GetDateTime(2), reader.GetDateTime(3), reader.GetDateTime(4)));
        }
        return result;
    }

    private async Task WriteSnapshotAsync(long id, DateTime? top, DateTime? up, DateTime firstSeen,
        DateTime now, CancellationToken cancellationToken)
    {
        await using var insert = await PostgresCommands.CreateAsync(db, """
            INSERT INTO roblox_chart_tracking_snapshots(id, universe_id, last_top_seen_at_utc,
                last_up_seen_at_utc, first_tracked_at_utc, persisted_at_utc, expires_at_utc)
            VALUES (@id, @universe, @top, @up, @first, @now, @now + INTERVAL '1080 hours')
            """, cancellationToken, ("id", Guid.NewGuid()), ("universe", id), ("top", top),
            ("up", up), ("first", firstSeen), ("now", now));
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DateTime UtcDay(DateTime date) => DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
    private static DateTime UtcSixHourSlot(DateTime date) => UtcDay(date).AddHours(date.Hour / 6 * 6);
    private static DateTime? MaxUtc(DateTime? left, DateTime? right)
    {
        if (!left.HasValue) return right;
        if (!right.HasValue) return left;
        return left.Value >= right.Value ? left : right;
    }
    private static Guid StableId(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));

    private sealed record TrackingSnapshot(long UniverseId, DateTime? LastTopSeenAtUtc,
        DateTime? LastUpSeenAtUtc, DateTime FirstTrackedAtUtc, DateTime PersistedAtUtc);
}
