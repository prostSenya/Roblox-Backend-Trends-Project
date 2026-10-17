using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.Persistence;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public sealed class PostgresExportCompletionStore(TrendsDbContext db, IJobQueue queue) : IExportCompletionStore
{
	public async Task<bool> CompleteAsync(JobLease lease, Guid reportId, string fileUrl, CancellationToken cancellationToken)
	{
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		var current = await db.Jobs.FromSqlInterpolated($"""
			SELECT * FROM jobs WHERE job_id = {lease.JobId} AND lease_token = {lease.LeaseToken}
			    AND job_type = 'export' AND status = 'running'
			    AND lease_until_utc > statement_timestamp() AND expires_at_utc > statement_timestamp() FOR UPDATE
			""").IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
		if (current is null)
		{
			return false;
		}
		if (await db.AnalysisSnapshots.AnyAsync(row => row.SnapshotId == reportId, cancellationToken) == false)
		{
			throw new JobExecutionException("report_expired_or_not_found");
		}
		var export = await db.ExportJobs.SingleOrDefaultAsync(row => row.JobId == lease.JobId && row.ReportId == reportId && row.Provider == "google_drive", cancellationToken)
			?? throw new JobExecutionException("export_expired_or_not_found");
		export.Status = "completed";
		export.FileUrl = fileUrl;
		export.ErrorCode = null;
		await db.SaveChangesAsync(cancellationToken);
		if (await queue.CompleteAsync(lease.JobId, lease.LeaseToken, reportId, cancellationToken) == false)
		{
			return false;
		}
		await transaction.CommitAsync(cancellationToken);
		return true;
	}
}
