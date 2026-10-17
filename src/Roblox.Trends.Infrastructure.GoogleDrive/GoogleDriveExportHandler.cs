using System.Text.Json;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public sealed class GoogleDriveExportHandler(ISnapshotStore snapshots, IJobQueue queue,
	IExportCompletionStore completion, GoogleDriveClient client, TimeProvider timeProvider)
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);
	private static readonly TimeSpan s_leaseDuration = TimeSpan.FromMinutes(2);
	private static readonly TimeSpan s_operationTimeout = TimeSpan.FromSeconds(60);

	public async Task<bool> ExecuteAsync(JobLease lease, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(lease);
		cancellationToken.ThrowIfCancellationRequested();
		if (lease.JobType != "export")
		{
			throw new JobExecutionException("invalid_export_job_type");
		}
		if (lease.LeaseUntilUtc <= timeProvider.GetUtcNow().UtcDateTime)
		{
			return false;
		}
		using var timeout = new CancellationTokenSource(s_operationTimeout, timeProvider);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		try
		{
			DriveExportPayload request = JsonSerializer.Deserialize<DriveExportPayload>(lease.PayloadJson, s_jsonOptions)
				?? throw new JobExecutionException("invalid_export_payload");
			if (request.ReportId == Guid.Empty || request.Format is not ("json" or "csv"))
			{
				throw new JobExecutionException("invalid_export_payload");
			}
			AnalysisSnapshotDto snapshot = await snapshots.ReadAsync(request.ReportId, operation.Token)
				?? throw new JobExecutionException("report_expired_or_not_found");
			ExportFile file = ExportFileBuilder.Build(snapshot, request.Format);
			DriveExportCheckpoint? checkpoint = string.IsNullOrEmpty(lease.CheckpointJson) ? null
				: JsonSerializer.Deserialize<DriveExportCheckpoint>(lease.CheckpointJson, s_jsonOptions);
			if (string.IsNullOrEmpty(lease.CheckpointJson) == false &&
				(checkpoint is null || GoogleDriveClient.IsValidFileId(checkpoint.FileId) == false))
			{
				throw new JobExecutionException("invalid_export_checkpoint");
			}
			string fileId = checkpoint?.FileId ?? await client.GenerateFileIdAsync(operation.Token);
			string checkpointJson = JsonSerializer.Serialize(new DriveExportCheckpoint(fileId), s_jsonOptions);
			if (await queue.RenewAsync(lease.JobId, lease.LeaseToken, s_leaseDuration, checkpointJson, operation.Token) == false)
			{
				return false;
			}
			string fileUrl = await client.UploadAsync(fileId, file, operation.Token);
			return await completion.CompleteAsync(lease, request.ReportId, fileUrl, operation.Token);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
		{
			throw new JobExecutionException("google_drive_timeout", true);
		}
		catch (HttpRequestException)
		{
			throw new JobExecutionException("google_drive_network_error", true);
		}
		catch (JsonException)
		{
			throw new JobExecutionException("invalid_export_payload");
		}
	}
}
