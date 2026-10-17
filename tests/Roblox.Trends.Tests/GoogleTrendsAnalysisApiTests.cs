using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GoogleTrendsAnalysisApiTests(DevelopmentApiFactory factory) : IClassFixture<DevelopmentApiFactory>
{
	[Theory]
	[InlineData("empty")]
	[InlineData("missing_source")]
	public async Task InvalidExplicitImportSelectionIsRejectedBeforeCallingJobs(string invalid)
	{
		var jobs = new CapturingJobs();
		using var configured = Configure(jobs);
		using var client = configured.CreateClient();
		AnalysisJobRequestDto request = Request() with
		{
			GoogleTrendsImportId = invalid == "empty" ? Guid.Empty : Guid.NewGuid(),
			SourceIds = invalid == "missing_source" ? ["roblox"] : ["google_trends"]
		};
		using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/analysis/jobs", request);
		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Equal(0, jobs.Calls);
		Assert.Contains("googleTrendsImportId", await response.Content.ReadAsStringAsync());
	}

	[Fact]
	public async Task ExplicitImportIdIsPreservedWhenTheExistingEndpointAcceptsTheJob()
	{
		var jobs = new CapturingJobs();
		using var configured = Configure(jobs);
		using var client = configured.CreateClient();
		Guid importId = Guid.NewGuid();
		using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/analysis/jobs", Request() with { GoogleTrendsImportId = importId });
		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		Assert.Equal(importId, jobs.Last!.GoogleTrendsImportId);
		Assert.Equal(jobs.JobId, (await response.Content.ReadFromJsonAsync<JobAcceptedDto>())!.JobId);
		Assert.Equal("/api/v1/analysis/jobs/" + jobs.JobId, response.Headers.Location!.OriginalString);
		AnalysisJobRequestDto restored = JsonSerializer.Deserialize<AnalysisJobRequestDto>(
			JsonSerializer.Serialize(jobs.Last, new JsonSerializerOptions(JsonSerializerDefaults.Web)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
		Assert.Equal(importId, restored.GoogleTrendsImportId);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task HistoricalRequestsWithoutImportPropertyRemainValid(bool selectGoogleTrends)
	{
		var jobs = new CapturingJobs();
		using var configured = Configure(jobs);
		using var client = configured.CreateClient();
		JsonObject request = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(Request() with
		{
			SourceIds = selectGoogleTrends ? ["roblox", "google_trends"] : ["roblox"]
		}, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
		request.Remove("googleTrendsImportId");
		using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/analysis/jobs", request);
		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		Assert.Null(jobs.Last!.GoogleTrendsImportId);
		Assert.Equal(1, jobs.Calls);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task UnconfiguredStorageReturns503ForValidRequestsWithOrWithoutExplicitImport(bool selectImport)
	{
		using var client = factory.CreateClient();
		using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/analysis/jobs", Request() with
		{
			GoogleTrendsImportId = selectImport ? Guid.NewGuid() : null
		});
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		Assert.Null(response.Headers.Location);
		Assert.Contains("persistence_not_configured", await response.Content.ReadAsStringAsync());
	}

	private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Configure(CapturingJobs jobs) =>
		factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IAnalysisJobs>();
			services.AddSingleton<IAnalysisJobs>(jobs);
		}));

	private static AnalysisJobRequestDto Request() => new("30d", ["roblox", "google_trends"], [], [], new([1], null, null), "normal");

	private sealed class CapturingJobs : IAnalysisJobs
	{
		public Guid JobId { get; } = Guid.NewGuid();
		public AnalysisJobRequestDto? Last { get; private set; }
		public int Calls { get; private set; }
		public Task<BackendResult<JobAcceptedDto>> CreateAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken)
		{
			Last = request;
			Calls++;
			return Task.FromResult(BackendResult<JobAcceptedDto>.Success(new(JobId)));
		}
		public Task<BackendResult<AnalysisJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<AnalysisSnapshotDto>> GetSnapshotAsync(Guid snapshotId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
