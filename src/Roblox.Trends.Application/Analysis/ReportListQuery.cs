using System.Text.Json;

namespace Roblox.Trends.Application.Analysis;

public sealed class ReportListQuery
{
	public const int MaximumPageSize = 100;
	public static readonly TimeSpan CursorLifetime = TimeSpan.FromMinutes(5);
	private const int MaximumCursorLength = 1024;
	private const int CursorVersion = 1;

	private ReportListQuery(int pageSize, DateTime asOfUtc, DateTime? beforeCreatedAtUtc, Guid? beforeSnapshotId)
	{
		PageSize = pageSize;
		AsOfUtc = asOfUtc;
		BeforeCreatedAtUtc = beforeCreatedAtUtc;
		BeforeSnapshotId = beforeSnapshotId;
	}

	public int PageSize { get; }
	public DateTime AsOfUtc { get; }
	public DateTime? BeforeCreatedAtUtc { get; }
	public Guid? BeforeSnapshotId { get; }

	public static bool TryCreate(int pageSize, string? cursor, DateTime nowUtc, out ReportListQuery? query, out string? error)
	{
		query = null;
		error = "invalid_report_pagination";
		if (pageSize is < 1 or > MaximumPageSize || nowUtc.Kind != DateTimeKind.Utc)
		{
			return false;
		}
		if (cursor is null)
		{
			query = new(pageSize, nowUtc, null, null);
			error = null;
			return true;
		}
		if (cursor.Length is 0 or > MaximumCursorLength)
		{
			return false;
		}

		Continuation? continuation;
		try
		{
			string encoded = cursor.Replace('-', '+').Replace('_', '/');
			encoded = encoded.PadRight((encoded.Length + 3) / 4 * 4, '=');
			continuation = JsonSerializer.Deserialize<Continuation>(Convert.FromBase64String(encoded));
		}
		catch (Exception exception) when (exception is FormatException or JsonException)
		{
			return false;
		}
		if (continuation is null || continuation.Version != CursorVersion
			|| continuation.AsOfUtc.Kind != DateTimeKind.Utc || continuation.BeforeCreatedAtUtc.Kind != DateTimeKind.Utc
			|| continuation.AsOfUtc > nowUtc || continuation.BeforeCreatedAtUtc > continuation.AsOfUtc
			|| continuation.BeforeSnapshotId == Guid.Empty)
		{
			return false;
		}
		if (nowUtc - continuation.AsOfUtc >= CursorLifetime)
		{
			error = "report_cursor_expired";
			return false;
		}

		query = new(pageSize, continuation.AsOfUtc, continuation.BeforeCreatedAtUtc, continuation.BeforeSnapshotId);
		error = null;
		return true;
	}

	public string CreateNextCursor(DateTime createdAtUtc, Guid snapshotId) =>
		Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new Continuation(CursorVersion, AsOfUtc, createdAtUtc, snapshotId)))
			.TrimEnd('=').Replace('+', '-').Replace('/', '_');

	private sealed record Continuation(int Version, DateTime AsOfUtc, DateTime BeforeCreatedAtUtc, Guid BeforeSnapshotId);
}
