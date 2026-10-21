using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Export.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresExportTests(ExportPostgresFixture fixture) : IClassFixture<ExportPostgresFixture>, IAsyncLifetime
{
	private static readonly IOptions<GoogleDriveOptions> s_options = Options.Create(new GoogleDriveOptions { AccessToken = "fake-test-token" });

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task CreationCommitsBothQueueAndExportRowsBeforeReturningAnAcceptedIdAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		var jobs = ExportJobs(db);

		var accepted = await jobs.CreateGoogleDriveAsync(report.SnapshotId, "csv", CancellationToken.None);

		Assert.Equal(BackendResultKind.Success, accepted.Kind);
		Guid jobId = Assert.IsType<ExportJobAcceptedDto>(accepted.Value).JobId;
		await using TrendsDbContext persisted = fixture.CreateContext();
		JobRow job = await persisted.Jobs.SingleAsync(row => row.JobId == jobId);
		ExportJobRow export = await persisted.ExportJobs.SingleAsync(row => row.JobId == jobId);
		AnalysisSnapshotRow snapshot = await persisted.AnalysisSnapshots.SingleAsync(row => row.SnapshotId == report.SnapshotId);
		Assert.Equal("export", job.JobType);
		Assert.Equal("google_drive", job.SourceId);
		Assert.Equal("queued", job.Status);
		Assert.Equal(report.SnapshotId, export.ReportId);
		Assert.Equal("queued", export.Status);
		Assert.True(export.ExpiresAtUtc <= snapshot.ExpiresAtUtc);
		Assert.True(export.ExpiresAtUtc <= job.ExpiresAtUtc);
		using var payload = JsonDocument.Parse(job.PayloadJson);
		Assert.Equal(report.SnapshotId, payload.RootElement.GetProperty("reportId").GetGuid());
		Assert.Equal("csv", payload.RootElement.GetProperty("format").GetString());
		Assert.Equal(2, payload.RootElement.EnumerateObject().Count());
		Assert.Equal("queued", (await jobs.GetStatusAsync(jobId, CancellationToken.None)).Value!.Status);
	}

	[Fact]
	public async Task AFailureAfterTheQueueInsertRollsBackTheAcceptedJobAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		var queue = new InterceptQueue(new PostgresJobQueue(db)) { ThrowAfterEnqueue = true };
		var jobs = new PostgresExportJobs(db, queue, s_options, TimeProvider.System);

		await Assert.ThrowsAsync<SimulatedEnqueueException>(() => jobs.CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None));

		await using TrendsDbContext persisted = fixture.CreateContext();
		Assert.Equal(0, await persisted.Jobs.CountAsync());
		Assert.Equal(0, await persisted.ExportJobs.CountAsync());
	}

	[Fact]
	public async Task StatusUsesTheQueueStateAndSafeErrorCodeWhenTheExportRowStillSaysQueuedAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		var jobs = ExportJobs(db);
		Guid jobId = (await jobs.CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		JobLease lease = await ClaimAsync(db);
		Assert.Equal(jobId, lease.JobId);
		Assert.Equal("running", (await jobs.GetStatusAsync(jobId, CancellationToken.None)).Value!.Status);
		Assert.True(await new PostgresJobQueue(db).FailOrRetryAsync(jobId, lease.LeaseToken,
			"google_drive_forbidden", false, TimeSpan.Zero, CancellationToken.None));

		ExportJobStatusDto status = Assert.IsType<ExportJobStatusDto>((await jobs.GetStatusAsync(jobId, CancellationToken.None)).Value);

		Assert.Equal("failed", status.Status);
		Assert.Equal("google_drive_forbidden", status.ErrorCode);
		Assert.Equal("Export did not complete; see errorCode.", status.ErrorMessage);
		Assert.Null(status.FileUrl);
		Assert.Equal("queued", (await db.ExportJobs.AsNoTracking().SingleAsync()).Status);
	}

	[Fact]
	public async Task RealQueueAndCompletionCommitOneFakeUploadedFileAndItsDurableCheckpointAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		var jobs = ExportJobs(db);
		Guid jobId = (await jobs.CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		JobLease lease = await ClaimAsync(db);
		var queue = new PostgresJobQueue(db);
		int uploads = 0;
		using var http = new HttpClient(new FakeDriveHttp(async (request, cancellationToken) =>
		{
			Assert.Equal("www.googleapis.com", request.RequestUri!.Host);
			if (request.Method == HttpMethod.Get)
			{
				return JsonReply("{\"ids\":[\"persistent_file_123\"]}");
			}
			uploads++;
			await using TrendsDbContext observer = fixture.CreateContext();
			string? checkpointJson = (await observer.Jobs.AsNoTracking().SingleAsync(row => row.JobId == jobId, cancellationToken)).CheckpointJson;
			using var checkpoint = JsonDocument.Parse(Assert.IsType<string>(checkpointJson));
			Assert.Equal("persistent_file_123", checkpoint.RootElement.GetProperty("fileId").GetString());
			return JsonReply("{\"id\":\"persistent_file_123\"}");
		}));
		var handler = new GoogleDriveExportHandler(new PostgresSnapshotStore(db), queue,
			new PostgresExportCompletionStore(db, queue), new GoogleDriveClient(http, s_options), TimeProvider.System);

		Assert.True(await handler.ExecuteAsync(lease, CancellationToken.None));

		await using TrendsDbContext persisted = fixture.CreateContext();
		ExportJobStatusDto status = Assert.IsType<ExportJobStatusDto>((await ExportJobs(persisted).GetStatusAsync(jobId, CancellationToken.None)).Value);
		Assert.Equal("completed", status.Status);
		Assert.Equal("https://drive.google.com/file/d/persistent_file_123/view", status.FileUrl);
		Assert.Null(status.ErrorCode);
		JobRow job = await persisted.Jobs.SingleAsync(row => row.JobId == jobId);
		Assert.Equal(report.SnapshotId, job.ResultId);
		Assert.Null(job.LeaseToken);
		Assert.Equal("completed", (await persisted.ExportJobs.SingleAsync()).Status);
		Assert.Equal(1, uploads);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ProviderCooldownPersistsInTheRealQueueAndRetryReusesTheReservedFileAsync(bool useDate)
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		Guid jobId = (await ExportJobs(db).CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		JobLease lease = await ClaimAsync(db);
		var queue = new PostgresJobQueue(db);
		int generatedIds = 0;
		int uploads = 0;
		using var http = new HttpClient(new FakeDriveHttp(async (request, cancellationToken) =>
		{
			if (request.Method == HttpMethod.Get)
			{
				generatedIds++;
				return JsonReply("{\"ids\":[\"cooldown_file\"]}");
			}
			uploads++;
			string payload = await request.Content!.ReadAsStringAsync(cancellationToken);
			Assert.Contains("cooldown_file", payload);
			if (uploads > 1) return JsonReply("{\"id\":\"cooldown_file\"}");
			var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
			response.Headers.RetryAfter = useDate
				? new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(2))
				: new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
			return response;
		}));
		var handler = new GoogleDriveExportHandler(new PostgresSnapshotStore(db), queue,
			new PostgresExportCompletionStore(db, queue), new GoogleDriveClient(http, s_options, TimeProvider.System), TimeProvider.System);
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(lease, CancellationToken.None));
		Assert.Equal("google_drive_unavailable", error.Code);
		Assert.True(error.Retryable);
		DateTime deadline = Assert.IsType<DateTime>(error.RetryNotBeforeUtc);
		Assert.True(await queue.FailOrRetryAsync(jobId, lease.LeaseToken, error.Code, error.Retryable,
			deadline - DateTime.UtcNow, CancellationToken.None));
		await using TrendsDbContext observer = fixture.CreateContext();
		JobRow deferred = await observer.Jobs.AsNoTracking().SingleAsync(row => row.JobId == jobId);
		Assert.Equal("queued", deferred.Status);
		Assert.True(deferred.AvailableAtUtc >= deadline);
		Assert.Contains("cooldown_file", deferred.CheckpointJson);
		Assert.Null(await queue.ClaimAsync(["export"], "google_drive", "before-cooldown", TimeSpan.FromMinutes(2), default));
		// Advance only this disposable job's eligibility; do not wait or shorten a production deadline.
		await observer.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET available_at_utc = statement_timestamp() - INTERVAL '1 second' WHERE job_id = {jobId}");
		JobLease retried = await ClaimAsync(db);
		Assert.NotEqual(lease.LeaseToken, retried.LeaseToken);
		Assert.Equal(deferred.CheckpointJson, retried.CheckpointJson);
		Assert.True(await handler.ExecuteAsync(retried, default));
		Assert.Equal(1, generatedIds);
		Assert.Equal(2, uploads);
		ExportJobStatusDto completed = Assert.IsType<ExportJobStatusDto>((await ExportJobs(observer).GetStatusAsync(jobId, default)).Value);
		Assert.Equal("completed", completed.Status);
		Assert.Equal("https://drive.google.com/file/d/cooldown_file/view", completed.FileUrl);
	}

	[Fact]
	public async Task ReclaimedJobRejectsCompletionFromItsPreviousLeaseOwnerAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		Guid jobId = (await ExportJobs(db).CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		JobLease oldLease = await ClaimAsync(db);
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET lease_until_utc = statement_timestamp() - INTERVAL '1 second' WHERE job_id = {jobId}");
		JobLease currentLease = await ClaimAsync(db);
		Assert.NotEqual(oldLease.LeaseToken, currentLease.LeaseToken);
		var completion = new PostgresExportCompletionStore(db, new PostgresJobQueue(db));

		Assert.False(await completion.CompleteAsync(oldLease, report.SnapshotId, "https://drive.google.com/file/d/old/view", CancellationToken.None));

		await using TrendsDbContext observer = fixture.CreateContext();
		Assert.Equal("running", (await observer.Jobs.SingleAsync()).Status);
		Assert.Equal(currentLease.LeaseToken, (await observer.Jobs.SingleAsync()).LeaseToken);
		Assert.Null((await observer.ExportJobs.SingleAsync()).FileUrl);
		Assert.Equal("queued", (await observer.ExportJobs.SingleAsync()).Status);
		Assert.True(await completion.CompleteAsync(currentLease, report.SnapshotId,
			"https://drive.google.com/file/d/current/view", CancellationToken.None));
	}

	[Fact]
	public async Task FailedCompletionFenceRollsBackTheExportUrlAndStatusAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		Guid jobId = (await ExportJobs(db).CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		JobLease lease = await ClaimAsync(db);
		var completion = new PostgresExportCompletionStore(db, new InterceptQueue(new PostgresJobQueue(db)) { RejectCompletion = true });

		Assert.False(await completion.CompleteAsync(lease, report.SnapshotId,
			"https://drive.google.com/file/d/not_committed/view", CancellationToken.None));

		await using TrendsDbContext observer = fixture.CreateContext();
		ExportJobRow export = await observer.ExportJobs.SingleAsync(row => row.JobId == jobId);
		Assert.Equal("queued", export.Status);
		Assert.Null(export.FileUrl);
		Assert.Equal("running", (await observer.Jobs.SingleAsync()).Status);
	}

	[Fact]
	public async Task ExpiredReportCannotCreateAnExportJobAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync(expired: true);
		await using TrendsDbContext db = fixture.CreateContext();

		var result = await ExportJobs(db).CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None);

		Assert.Equal(BackendResultKind.NotFound, result.Kind);
		Assert.Equal(0, await db.Jobs.CountAsync());
		Assert.Equal(0, await db.ExportJobs.CountAsync());
	}

	[Fact]
	public async Task ReportExpiryDuringFakeUploadPreventsCompletionWithoutDeletingTheDurableCheckpointAsync()
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		Guid jobId = (await ExportJobs(db).CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		JobLease lease = await ClaimAsync(db);
		var queue = new PostgresJobQueue(db);
		using var http = new HttpClient(new FakeDriveHttp(async (request, _) =>
		{
			if (request.Method == HttpMethod.Get)
			{
				return JsonReply("{\"ids\":[\"expiry_file_123\"]}");
			}
			await using TrendsDbContext expiry = fixture.CreateContext();
			await expiry.Database.ExecuteSqlInterpolatedAsync($"""
				UPDATE analysis_snapshots SET persisted_at_utc = statement_timestamp() - INTERVAL '2 days',
				    expires_at_utc = statement_timestamp() - INTERVAL '1 day' WHERE snapshot_id = {report.SnapshotId}
				""");
			return JsonReply("{\"id\":\"expiry_file_123\"}");
		}));
		var handler = new GoogleDriveExportHandler(new PostgresSnapshotStore(db), queue,
			new PostgresExportCompletionStore(db, queue), new GoogleDriveClient(http, s_options), TimeProvider.System);

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(lease, CancellationToken.None));

		Assert.Equal("report_expired_or_not_found", error.Code);
		Assert.False(error.Retryable);
		await using TrendsDbContext observer = fixture.CreateContext();
		ExportJobRow export = await observer.ExportJobs.SingleAsync(row => row.JobId == jobId);
		Assert.Null(export.FileUrl);
		Assert.Equal("queued", export.Status);
		Assert.Contains("expiry_file_123", (await observer.Jobs.SingleAsync()).CheckpointJson);
		Assert.True(await queue.FailOrRetryAsync(jobId, lease.LeaseToken, error.Code, error.Retryable, TimeSpan.Zero, CancellationToken.None));
		Assert.Equal("failed", (await ExportJobs(db).GetStatusAsync(jobId, CancellationToken.None)).Value!.Status);
	}

	[Theory]
	[InlineData("export_jobs")]
	[InlineData("jobs")]
	public async Task StatusHidesExpiredRowsOnBothSidesOfTheJoinAsync(string expiredTable)
	{
		AnalysisSnapshotDto report = await SeedSnapshotAsync();
		await using TrendsDbContext db = fixture.CreateContext();
		Guid jobId = (await ExportJobs(db).CreateGoogleDriveAsync(report.SnapshotId, "json", CancellationToken.None)).Value!.JobId;
		if (expiredTable == "export_jobs")
		{
			await db.Database.ExecuteSqlInterpolatedAsync($"""
				UPDATE export_jobs SET persisted_at_utc = statement_timestamp() - INTERVAL '2 days',
				    expires_at_utc = statement_timestamp() - INTERVAL '1 day' WHERE job_id = {jobId}
				""");
		}
		else
		{
			await db.Database.ExecuteSqlInterpolatedAsync($"""
				UPDATE jobs SET persisted_at_utc = statement_timestamp() - INTERVAL '2 days',
				    expires_at_utc = statement_timestamp() - INTERVAL '1 day' WHERE job_id = {jobId}
				""");
		}

		var status = await ExportJobs(db).GetStatusAsync(jobId, CancellationToken.None);

		Assert.Equal(BackendResultKind.NotFound, status.Kind);
	}

	private static PostgresExportJobs ExportJobs(TrendsDbContext db) => new(db, new PostgresJobQueue(db), s_options, TimeProvider.System);

	private static async Task<JobLease> ClaimAsync(TrendsDbContext db) => Assert.IsType<JobLease>(await new PostgresJobQueue(db)
		.ClaimAsync(["export"], "google_drive", "export-integration", TimeSpan.FromMinutes(2), CancellationToken.None));

	private async Task<AnalysisSnapshotDto> SeedSnapshotAsync(bool expired = false)
	{
		DateTime now = DateTime.UtcNow;
		var snapshot = new AnalysisSnapshotDto(Guid.NewGuid(), "export-integration-v1", now, now.AddDays(-7), now,
			[new GameListItemDto(1, "Example", "Developer", null, null, 100.125m, 2, null, 0.5m, null, "insufficient_history", "low")],
			new AnalysisExplanationDto("within-scale", ["metricKey"], ["limited history"], []));
		await using TrendsDbContext db = fixture.CreateContext();
		db.AnalysisSnapshots.Add(new AnalysisSnapshotRow
		{
			SnapshotId = snapshot.SnapshotId, AlgorithmVersion = snapshot.AlgorithmVersion,
			CreatedAtUtc = snapshot.CreatedAtUtc, PeriodStartUtc = snapshot.PeriodStartUtc, PeriodEndUtc = snapshot.PeriodEndUtc,
			GamesJson = JsonSerializer.Serialize(snapshot), InputsJson = "{}",
			PersistedAtUtc = expired ? now.AddDays(-2) : now,
			ExpiresAtUtc = expired ? now.AddDays(-1) : now.AddDays(1)
		});
		await db.SaveChangesAsync();
		return snapshot;
	}

	private static HttpResponseMessage JsonReply(string json) => new(HttpStatusCode.OK)
	{
		Content = new StringContent(json, Encoding.UTF8, "application/json")
	};

	private sealed class FakeDriveHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			responseFactory(request, cancellationToken);
	}

	private sealed class SimulatedEnqueueException : Exception;

	private sealed class InterceptQueue(IJobQueue inner) : IJobQueue
	{
		public bool ThrowAfterEnqueue { get; init; }
		public bool RejectCompletion { get; init; }

		public async Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken)
		{
			Guid jobId = await inner.EnqueueAsync(request, cancellationToken);
			return ThrowAfterEnqueue ? throw new SimulatedEnqueueException() : jobId;
		}
		public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken) =>
			RejectCompletion ? Task.FromResult(false) : inner.CompleteAsync(jobId, leaseToken, resultId, cancellationToken);
		public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken) =>
			inner.ClaimAsync(allowedJobTypes, sourceId, owner, leaseDuration, cancellationToken);
		public Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson, CancellationToken cancellationToken) =>
			inner.RenewAsync(jobId, leaseToken, leaseDuration, checkpointJson, cancellationToken);
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable, TimeSpan retryDelay, CancellationToken cancellationToken) =>
			inner.FailOrRetryAsync(jobId, leaseToken, errorCode, retryable, retryDelay, cancellationToken);
	}
}
