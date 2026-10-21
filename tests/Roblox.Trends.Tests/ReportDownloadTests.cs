using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ReportDownloadTests
{
	private static readonly Guid s_reportId = Guid.Parse("11111111-1111-1111-1111-111111111111");
	private static readonly DateTime s_createdAtUtc = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);

	[Theory]
	[InlineData(null)]
	[InlineData("json")]
	public async Task JsonDownloadReturnsTheServerSnapshotAsAnAttachmentAsync(string? format)
	{
		using WebApplicationFactory<Program> factory = CreateFactory(new SnapshotStorage(CreateSnapshot()));
		using HttpClient client = CreateClient(factory);
		string route = $"/api/v1/reports/{s_reportId:D}/download" + (format is null ? string.Empty : "?format=" + format);
		using HttpResponseMessage response = await client.GetAsync(route);

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
		Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
		Assert.Equal("roblox-trends-11111111111111111111111111111111.json", response.Content.Headers.ContentDisposition?.FileNameStar);
		using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
		Assert.Equal("11111111-1111-1111-1111-111111111111", body.RootElement.GetProperty("snapshotId").GetString());
		Assert.Equal("retained-fixture-v1", body.RootElement.GetProperty("algorithmVersion").GetString());
		Assert.Equal("2026-10-20T12:00:00Z", body.RootElement.GetProperty("createdAtUtc").GetString());
		Assert.Equal("  =2+2, \"выживание\"", body.RootElement.GetProperty("games")[0].GetProperty("name").GetString());
		Assert.Equal(12.5m, body.RootElement.GetProperty("games")[0].GetProperty("visitsDelta7d").GetDecimal());
		Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("games")[0].GetProperty("opportunityScore").ValueKind);
	}

	[Fact]
	public async Task CsvDownloadUsesServerColumnsInvariantNumbersAndSafeSpreadsheetTextAsync()
	{
		using WebApplicationFactory<Program> factory = CreateFactory(new SnapshotStorage(CreateSnapshot()));
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage response = await client.GetAsync($"/api/v1/reports/{s_reportId:D}/download?format=csv");

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
		Assert.Equal("roblox-trends-11111111111111111111111111111111.csv", response.Content.Headers.ContentDisposition?.FileNameStar);
		string body = await response.Content.ReadAsStringAsync();
		Assert.StartsWith("snapshotId,algorithmVersion,createdAtUtc,periodStartUtc,periodEndUtc,universeId,name,developerName,mainMechanic,theme,visitsDelta7d,ccuNow,", body);
		Assert.Contains("700,\"'  =2+2, \"\"выживание\"\"\",\"Creator\",\"survival\",,12.5,0,,,,\"insufficient_history\",\"low\"", body);
		Assert.Contains("2026-10-20T12:00:00.0000000Z", body);
		Assert.EndsWith("\r\n", body);
	}

	[Fact]
	public async Task DownloadPreservesTheServerExportSizeLimitWithAnExplicitHttpFailureAsync()
	{
		AnalysisSnapshotDto snapshot = CreateSnapshot();
		snapshot = snapshot with { Games = [snapshot.Games[0] with { Name = new string('x', 4 * 1024 * 1024) }] };
		using WebApplicationFactory<Program> factory = CreateFactory(new SnapshotStorage(snapshot));
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage response = await client.GetAsync($"/api/v1/reports/{s_reportId:D}/download?format=json");

		Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
		using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
		Assert.Equal("export_too_large", body.RootElement.GetProperty("code").GetString());
	}

	[Theory]
	[InlineData("pdf")]
	[InlineData("JSON")]
	[InlineData("")]
	public async Task InvalidFormatIsRejectedBeforeReadingStorageAsync(string format)
	{
		using WebApplicationFactory<Program> factory = CreateFactory(new SnapshotStorage(null, unavailable: true));
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage response = await client.GetAsync($"/api/v1/reports/{s_reportId:D}/download?format={format}");

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task EmptyReportIdIsRejectedBeforeReadingStorageAsync()
	{
		using WebApplicationFactory<Program> factory = CreateFactory(new SnapshotStorage(null, unavailable: true));
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage response = await client.GetAsync("/api/v1/reports/00000000-0000-0000-0000-000000000000/download");

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task MissingOrExpiredReportsDoNotDownloadAsync(bool expired)
	{
		using WebApplicationFactory<Program> factory = CreateFactory(new SnapshotStorage(expired ? CreateSnapshot() : null, expired));
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage response = await client.GetAsync($"/api/v1/reports/{s_reportId:D}/download?format=json");

		Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
		using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
		Assert.Equal("not_found", body.RootElement.GetProperty("code").GetString());
		Assert.Null(response.Content.Headers.ContentDisposition);
	}

	[Theory]
	[InlineData(false, "persistence_not_configured")]
	[InlineData(true, "persistence_unavailable")]
	public async Task UnavailableStorageReturnsAProblemInsteadOfAnEmptyFileAsync(bool configured, string code)
	{
		using WebApplicationFactory<Program> factory = CreateFactory(configured ? new SnapshotStorage(null, unavailable: true) : null);
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage response = await client.GetAsync($"/api/v1/reports/{s_reportId:D}/download?format=csv");

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
		Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
		Assert.Null(response.Content.Headers.ContentDisposition);
	}

	private static AnalysisSnapshotDto CreateSnapshot() => new(s_reportId, "retained-fixture-v1", s_createdAtUtc,
		s_createdAtUtc.AddDays(-7), s_createdAtUtc,
		[new GameListItemDto(700, "  =2+2, \"выживание\"", "Creator", "survival", null, 12.5m, 0,
			null, null, null, "insufficient_history", "low")]);

	private static WebApplicationFactory<Program> CreateFactory(SnapshotStorage? storage = null) =>
		new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
		{
			builder.UseEnvironment("Development");
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", string.Empty);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			if (storage is not null)
			{
				builder.ConfigureServices(services =>
				{
					services.RemoveAll<IAnalysisJobs>();
					services.AddSingleton<IAnalysisJobs>(new PostgresAnalysisJobs(storage, storage, storage));
				});
			}
		});

	private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
		factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

	// The real AnalysisJobs use case reads this external storage boundary. No analysis
	// service or serializer is mocked; GET cannot enqueue or modify a snapshot.
	private sealed class SnapshotStorage(AnalysisSnapshotDto? snapshot, bool expired = false, bool unavailable = false)
		: ISnapshotStore, IJobQueue, IJobReader
	{
		public Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (unavailable)
			{
				throw new NpgsqlException("Disposable storage is unavailable.");
			}
			return Task.FromResult(!expired && snapshot?.SnapshotId == snapshotId ? snapshot : null);
		}

		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto value,
			DateTime inputsExpireAtUtc, string inputsJson, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner,
			TimeSpan leaseDuration, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration,
			string? checkpointJson, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId,
			CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable,
			TimeSpan retryDelay, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<JobInfo?> GetAsync(Guid jobId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
