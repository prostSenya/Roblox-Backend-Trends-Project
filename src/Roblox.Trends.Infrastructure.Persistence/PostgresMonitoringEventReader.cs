using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Bounded read of committed event facts. The DB clock serializes event IDs at commit;
/// observed time is deliberately not used as a cursor key.</summary>
public sealed class PostgresMonitoringEventReader(TrendsDbContext db, TimeProvider clock) : IMonitoringEventReader
{
    private const int MaximumLimit = 100;
    private const int MaximumCursorLength = 512;
    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        "job_queued", "job_deferred", "job_started", "job_retry_scheduled", "job_failed",
        "job_completed", "job_recovered", "observation_saved", "discovery_origin_saved"
    };

    public async Task<MonitoringEventPage> ReadAsync(MonitoringEventsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Limit is < 1 or > MaximumLimit ||
            (query.Kind is not null && !Kinds.Contains(query.Kind)) ||
            !SafeToken(query.SourceId) || query.UniverseId is <= 0 ||
            query.JobId == Guid.Empty || query.RunId == Guid.Empty ||
            query.Cursor?.Length > MaximumCursorLength)
        {
            throw new ArgumentException("Invalid event filters or page size.", nameof(query));
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        CursorState? state = DecodeCursor(query, now);
        long committedId;
        long? oldestId;
        DateTime? oldestRecorded;
        await using (var boundary = await PostgresCommands.CreateAsync(db, """
            SELECT c.last_id, first_event.event_id, first_event.recorded_at_utc
            FROM monitoring_event_clock c
            LEFT JOIN LATERAL (
                SELECT event_id, recorded_at_utc FROM monitoring_events
                WHERE expires_at_utc > @now ORDER BY event_id ASC LIMIT 1
            ) first_event ON TRUE
            WHERE c.singleton_id = 1
            """, cancellationToken, ("now", now)))
        await using (var reader = await boundary.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Monitoring event clock has not been initialized.");
            committedId = reader.GetInt64(0);
            oldestId = reader.IsDBNull(1) ? null : reader.GetInt64(1);
            oldestRecorded = reader.IsDBNull(2) ? null : reader.GetDateTime(2);
        }

        if (state is not null && (state.HighWatermark > committedId ||
            state.LastId > committedId ||
            state.Mode == "newer" && state.LastId > state.HighWatermark))
            throw new ArgumentException("Monitoring event cursor is invalid.", nameof(query));

        if (state is not null && state.LastId > 0 &&
            (oldestId is null || state.Mode == "newer" && state.LastId < oldestId.Value - 1 ||
                state.Mode == "older" && state.LastId < oldestId.Value))
            throw new MonitoringEventCursorExpiredException();

        string mode = state?.Mode ?? "older";
        long maxId = state?.HighWatermark ?? committedId;
        long lastId = state?.LastId ?? committedId + 1;
        // A polling cursor with LastId == HighWatermark begins a NEW committed range.
        if (mode == "newer" && lastId == maxId)
            maxId = committedId;

        string predicate = mode == "newer" ? "event_id > @last" : "event_id < @last";
        string order = mode == "newer" ? "ASC" : "DESC";
        var items = new List<MonitoringEventItem>(query.Limit + 1);
        await using (var command = await PostgresCommands.CreateAsync(db, $"""
            SELECT event_id,schema_version,kind,severity,reason_code,occurred_at_utc,
                   recorded_at_utc,source_id,universe_id,job_id,run_id,attempt_number,correlation_id
            FROM monitoring_events
            WHERE expires_at_utc > @now AND event_id <= @max AND {predicate}
              AND (@kind::text IS NULL OR kind = @kind)
              AND (@source::text IS NULL OR source_id = @source)
              AND (@universe::bigint IS NULL OR universe_id = @universe)
              AND (@job::uuid IS NULL OR job_id = @job)
              AND (@run::uuid IS NULL OR run_id = @run)
            ORDER BY event_id {order} LIMIT @take
            """, cancellationToken,
            ("now", now), ("max", maxId), ("last", lastId),
            ("kind", query.Kind), ("source", query.SourceId),
            ("universe", query.UniverseId), ("job", query.JobId),
            ("run", query.RunId), ("take", query.Limit + 1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new MonitoringEventItem(
                    reader.GetInt64(0), reader.GetInt16(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetDateTime(5), reader.GetDateTime(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetInt64(8),
                    reader.IsDBNull(9) ? null : reader.GetGuid(9),
                    reader.IsDBNull(10) ? null : reader.GetGuid(10),
                    reader.IsDBNull(11) ? null : reader.GetInt32(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12)));
            }
        }

        bool hasMore = items.Count > query.Limit;
        if (hasMore) items.RemoveAt(items.Count - 1);
        long lastReturned = items.Count == 0 ? lastId : items[^1].EventId;
        string? next = hasMore ? EncodeCursor(query, mode, maxId, lastReturned, now) : null;
        // Do not advance a polling watermark past an unconsumed bounded page.
        string? poll = hasMore ? null : EncodeCursor(query, "newer", maxId, maxId, now);
        bool reachedBoundary = mode == "older" && !hasMore;

        return new MonitoringEventPage(now, oldestRecorded, true,
            "committed_facts_since_task53_migration_retained_45_days",
            order == "ASC" ? "event_id_ascending" : "event_id_descending", maxId,
            items, next, poll, hasMore, reachedBoundary);
    }

    private static string? EncodeCursor(MonitoringEventsQuery query, string mode,
        long maxId, long lastId, DateTime issuedAtUtc)
    {
        string content = string.Join('|', "v1", mode, maxId.ToString(CultureInfo.InvariantCulture),
            lastId.ToString(CultureInfo.InvariantCulture), issuedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            Fingerprint(query));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(content))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static CursorState? DecodeCursor(MonitoringEventsQuery query, DateTime now)
    {
        if (query.Cursor is null) return null;
        try
        {
            string base64 = query.Cursor.Replace('-', '+').Replace('_', '/');
            if (base64.Length % 4 == 1) throw new FormatException();
            base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
            string[] parts = Encoding.UTF8.GetString(Convert.FromBase64String(base64)).Split('|');
            if (parts.Length != 6 || parts[0] != "v1" ||
                parts[1] is not ("older" or "newer") ||
                !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long high) ||
                !long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out long last) ||
                !long.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
                parts[5] != Fingerprint(query) || high < 0 || last < 0 ||
                parts[1] == "older" && last > high + 1 ||
                parts[1] == "newer" && last > high)
                throw new FormatException();
            DateTime issued = new(ticks, DateTimeKind.Utc);
            if (issued > now.AddMinutes(2)) throw new FormatException();
            if (issued <= now.AddDays(-45)) throw new MonitoringEventCursorExpiredException();
            return new CursorState(parts[1], high, last);
        }
        catch (MonitoringEventCursorExpiredException) { throw; }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            throw new ArgumentException("Invalid or mismatched monitoring event cursor.", nameof(query.Cursor));
        }
    }

    private static string Fingerprint(MonitoringEventsQuery query)
    {
        string canonical = string.Join('|', query.Kind, query.SourceId,
            query.UniverseId?.ToString(CultureInfo.InvariantCulture), query.JobId?.ToString("D"),
            query.RunId?.ToString("D"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..24];
    }

    private static bool SafeToken(string? token) => token is null ||
        (token.Length is > 0 and <= 128 && token.All(c => char.IsLetterOrDigit(c) && c <= 127 || c is '_' or '-' or '.'));

    private sealed record CursorState(string Mode, long HighWatermark, long LastId);
}
