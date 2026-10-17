using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Exports;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public sealed class PostgresExportJobs(TrendsDbContext db, IJobQueue queue, IOptions<GoogleDriveOptions> options, TimeProvider timeProvider) : IExportJobs
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<BackendResult<ExportJobAcceptedDto>> CreateGoogleDriveAsync(Guid reportId, string format, CancellationToken cancellationToken)
	{
		ArgumentOutOfRangeException.ThrowIfEqual(reportId, Guid.Empty);
		if (format is not ("json" or "csv"))
		{
			throw new ArgumentException("Supported export formats are json and csv.", nameof(format));
		}
		cancellationToken.ThrowIfCancellationRequested();
		if (options.Value.CredentialsConfigured == false)
		{
			return BackendResult<ExportJobAcceptedDto>.Unavailable("google_drive_credentials_not_configured");
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		DateTime? reportExpiry = await db.AnalysisSnapshots.Where(row => row.SnapshotId == reportId)
			.Select(row => (DateTime?)row.ExpiresAtUtc).SingleOrDefaultAsync(cancellationToken);
		DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
		if (reportExpiry is null || reportExpiry <= nowUtc)
		{
			return BackendResult<ExportJobAcceptedDto>.NotFound();
		}
		string payload = JsonSerializer.Serialize(new DriveExportPayload(reportId, format), s_jsonOptions);
		Guid jobId = await queue.EnqueueAsync(new JobRequest("export", payload, "google_drive"), cancellationToken);
		db.ExportJobs.Add(new ExportJobRow
		{
			JobId = jobId, ReportId = reportId, Provider = "google_drive", Status = "queued", PersistedAtUtc = nowUtc,
			ExpiresAtUtc = new[] { reportExpiry.Value, nowUtc.AddDays(45) }.Min()
		});
		await db.SaveChangesAsync(cancellationToken);
		await transaction.CommitAsync(cancellationToken);
		return BackendResult<ExportJobAcceptedDto>.Success(new ExportJobAcceptedDto(jobId));
	}

	public async Task<BackendResult<ExportJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken)
	{
		ExportJobStatusDto? status = await (
			from export in db.ExportJobs.AsNoTracking()
			join job in db.Jobs.AsNoTracking() on export.JobId equals job.JobId
			where export.JobId == jobId && job.JobType == "export" && export.Provider == "google_drive"
			select new ExportJobStatusDto(job.JobId, job.Status, export.Provider,
				job.Status == "completed" ? export.FileUrl : null, job.ErrorCode,
				job.ErrorCode == null ? null : "Export did not complete; see errorCode.")).SingleOrDefaultAsync(cancellationToken);
		return status is null ? BackendResult<ExportJobStatusDto>.NotFound() : BackendResult<ExportJobStatusDto>.Success(status);
	}
}
