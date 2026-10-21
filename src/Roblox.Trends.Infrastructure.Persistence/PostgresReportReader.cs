using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresReportReader(TrendsDbContext db) : IReportReader
{
	public async Task<BackendResult<ReportPageDto>> ReadAsync(ReportListQuery query, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(query);
		cancellationToken.ThrowIfCancellationRequested();
		DateTime nowUtc = db.RetentionNowUtc;
		if (query.AsOfUtc > nowUtc || nowUtc - query.AsOfUtc >= ReportListQuery.CursorLifetime)
		{
			return BackendResult<ReportPageDto>.Invalid("report_cursor_expired");
		}

		var reports = db.AnalysisSnapshots.AsNoTracking()
			.Where(row => row.PersistedAtUtc <= query.AsOfUtc && row.CreatedAtUtc <= query.AsOfUtc);
		if (query.BeforeCreatedAtUtc is { } beforeCreatedAtUtc && query.BeforeSnapshotId is { } beforeSnapshotId)
		{
			reports = reports.Where(row => EF.Functions.LessThan(
				ValueTuple.Create(row.CreatedAtUtc, row.SnapshotId), ValueTuple.Create(beforeCreatedAtUtc, beforeSnapshotId)));
		}
		var items = await reports.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.SnapshotId)
			.Select(row => new ReportListItemDto(row.SnapshotId, row.AlgorithmVersion, row.CreatedAtUtc,
				row.PeriodStartUtc, row.PeriodEndUtc, row.ExpiresAtUtc))
			.Take(query.PageSize + 1).ToListAsync(cancellationToken);
		bool hasMore = items.Count > query.PageSize;
		if (hasMore)
		{
			items.RemoveAt(items.Count - 1);
		}
		string? nextCursor = hasMore ? query.CreateNextCursor(items[^1].CreatedAtUtc, items[^1].SnapshotId) : null;
		return BackendResult<ReportPageDto>.Success(new(items, query.PageSize, query.AsOfUtc, nextCursor));
	}
}
