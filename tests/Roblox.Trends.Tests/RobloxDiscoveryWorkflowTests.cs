using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RobloxDiscoveryWorkflowTests(DevelopmentApiFactory factory) : IClassFixture<DevelopmentApiFactory>
{
	[Fact]
	public async Task HttpCreationReturnsAcceptedLocationAndDoesNotCallProvider()
	{
		var jobs = new CapturingJobs();
		await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IRobloxDiscoveryJobs>();
			services.AddSingleton<IRobloxDiscoveryJobs>(jobs);
		}));
		using var client = app.CreateClient();
		using HttpResponseMessage response = await client.PostAsync("/api/v1/roblox/discovery/jobs", null);
		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		Assert.Equal($"/api/v1/roblox/discovery/jobs/{jobs.Id:D}", response.Headers.Location!.OriginalString);
		Assert.Equal(jobs.Id, (await response.Content.ReadFromJsonAsync<JobAcceptedDto>())!.JobId);
		Assert.Equal(1, jobs.CreateCalls);
	}


	[Fact]
	public async Task GenreCatalogIsAccessibleWithoutConfiguredDatabase()
	{
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/roblox/discovery/catalog");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		RobloxDiscoveryCatalogDto? catalog = await response.Content.ReadFromJsonAsync<RobloxDiscoveryCatalogDto>();
		Assert.Equal(17, catalog!.Genres.Count);
		Assert.Equal(16, catalog.Sorts.Count);
		using var genreCreate = await client.PostAsync("/api/v1/roblox/discovery/jobs/genres", null);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, genreCreate.StatusCode);
		using var badPage = await client.GetAsync("/api/v1/roblox/discovery/runs/11111111-1111-1111-1111-111111111111/games?pageSize=101");
		Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);
	}

	[Fact]
	public async Task GenreJobCreationUsesSeparateTypeAndVersionedPayload()
	{
		var backend = new Backend();
		var jobs = new RobloxDiscoveryJobs(backend, backend, backend);
		Assert.Equal(backend.Id, (await jobs.CreateGenreAsync(default)).Value!.JobId);
		Assert.Equal(RobloxDiscoveryJobs.GenreJobType, backend.Request!.JobType);
		Assert.Equal(RobloxDiscoveryJobs.GenrePayload, backend.Request.PayloadJson);
		Assert.True(RobloxDiscoveryPlan.TryParse(backend.Request.PayloadJson, out var plan));
		Assert.Equal(2, plan.Version);
		var handler = new RobloxDiscoveryJobHandler(backend, backend);
		var lease = new JobLease(backend.Id, RobloxDiscoveryJobs.GenreJobType, backend.Request.PayloadJson,
			"roblox", Guid.NewGuid(), DateTime.UtcNow.AddMinutes(2), 1, null);
		Assert.True(await handler.ExecuteAsync(lease, default));
		Assert.Equal(2, backend.CapturedPlan!.Version);
	}

	[Theory]
	[InlineData("jobs", true)]
	[InlineData("jobs/11111111-1111-1111-1111-111111111111", false)]
	[InlineData("runs", false)]
	[InlineData("runs/11111111-1111-1111-1111-111111111111", false)]
	public async Task UnconfiguredDatabaseIsExplicitlyUnavailable(string route, bool post)
	{
		using var client = factory.CreateClient();
		using var response = post ? await client.PostAsync("/api/v1/roblox/discovery/" + route, null)
			: await client.GetAsync("/api/v1/roblox/discovery/" + route);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		Assert.Contains("persistence_not_configured", await response.Content.ReadAsStringAsync());
	}

	[Theory]
	[InlineData("page=0")]
	[InlineData("page=1000001")]
	[InlineData("pageSize=0")]
	[InlineData("pageSize=101")]
	public async Task InvalidPaginationIsRejectedBeforeDatabase(string query)
	{
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/roblox/discovery/runs?" + query);
		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task ApplicationEnqueuesFixedPolicyAndDoesNotConfuseOtherJobTypes()
	{
		var backend = new Backend();
		var jobs = new RobloxDiscoveryJobs(backend, backend, backend);
		Guid id = (await jobs.CreateAsync(default)).Value!.JobId;
		Assert.Equal(backend.Id, id);
		Assert.Equal("roblox_discovery", backend.Request!.JobType);
		Assert.Equal("roblox", backend.Request.SourceId);
		Assert.Equal(RobloxDiscoveryJobs.Payload, backend.Request.PayloadJson);
		backend.Job = new(id, "collection", "completed", id, null);
		Assert.Equal(BackendResultKind.NotFound, (await jobs.GetStatusAsync(id, default)).Kind);
		backend.Job = new(id, RobloxDiscoveryJobs.JobType, "completed", id, null);
		Assert.Equal(id, (await jobs.GetStatusAsync(id, default)).Value!.RunId);
	}

	[Theory]
	[InlineData("{}", "roblox_discovery", "roblox")]
	[InlineData("{\"country\":\"us\",\"device\":\"all\",\"sortIds\":[\"top-trending\",\"up-and-coming\"]}", "roblox_discovery", "roblox")]
	[InlineData("{", "roblox_discovery", "roblox")]
	[InlineData(RobloxDiscoveryJobs.Payload, "collection", "roblox")]
	[InlineData(RobloxDiscoveryJobs.Payload, "roblox_discovery", "youtube")]
	public async Task InvalidJobsNeverCallProviderOrWrite(string payload, string type, string source)
	{
		var backend = new Backend();
		var handler = new RobloxDiscoveryJobHandler(backend, backend);
		var lease = new JobLease(backend.Id, type, payload, source, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(2), 1, null);
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(lease, default));
		Assert.Equal("invalid_roblox_discovery_job", error.Code);
		Assert.Equal(0, backend.SourceCalls);
		Assert.Null(backend.Saved);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task HandlerPreservesUnavailableEvidenceAndFenceResult(bool owned)
	{
		var backend = new Backend { Owned = owned };
		var token = Guid.NewGuid();
		var lease = new JobLease(backend.Id, RobloxDiscoveryJobs.JobType, RobloxDiscoveryJobs.Payload, "roblox", token,
			DateTime.UtcNow.AddMinutes(2), 1, null);
		Assert.Equal(owned, await new RobloxDiscoveryJobHandler(backend, backend).ExecuteAsync(lease, default));
		Assert.Equal(1, backend.SourceCalls);
		Assert.Equal(token, backend.Token);
		Assert.Equal(backend.Id, backend.Saved!.Id);
		Assert.Equal("unavailable", backend.Saved.Status);
		Assert.All(backend.Saved.Charts, chart => Assert.False(chart.CanConfirmAbsence));
	}

	private sealed class CapturingJobs : IRobloxDiscoveryJobs
	{
		public Guid Id { get; } = Guid.NewGuid();
		public int CreateCalls { get; private set; }
		public Task<BackendResult<JobAcceptedDto>> CreateGenreAsync(CancellationToken token) => CreateAsync(token);
		public Task<BackendResult<JobAcceptedDto>> CreateAsync(CancellationToken token)
		{
			CreateCalls++;
			return Task.FromResult(BackendResult<JobAcceptedDto>.Success(new(Id)));
		}
		public Task<BackendResult<RobloxDiscoveryJobStatusDto>> GetStatusAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
		public Task<BackendResult<RobloxDiscoveryRunDto>> GetRunAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
		public Task<BackendResult<PagedResult<RobloxDiscoveryRunSummaryDto>>> ListRunsAsync(PageQuery query, CancellationToken token) => throw new NotSupportedException();
	}

	private sealed class Backend : IJobQueue, IJobReader, IRobloxDiscoveryRunStore, IRobloxChartsSource
	{
		public Guid Id { get; } = Guid.NewGuid();
		public JobRequest? Request { get; private set; }
		public JobInfo? Job { get; set; }
		public bool Owned { get; set; } = true;
		public int SourceCalls { get; private set; }
		public Guid Token { get; private set; }
		public RobloxDiscoveryRunDto? Saved { get; private set; }
		public RobloxDiscoveryPlan? CapturedPlan { get; private set; }
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken token) { Request = request; return Task.FromResult(Id); }
		public Task<JobInfo?> GetAsync(Guid id, CancellationToken token) => Task.FromResult(Job);
		public Task<bool> SaveAndCompleteAsync(Guid id, Guid token, RobloxDiscoveryRunDto run, CancellationToken ct)
		{
			Saved = run; Token = token; return Task.FromResult(Owned);
		}
		public Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid id, RobloxDiscoveryPlan plan, CancellationToken token)
		{
			CapturedPlan = plan;
			return DiscoverAsync(id, token);
		}
		public Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid id, CancellationToken token)
		{
			SourceCalls++;
			DateTime now = DateTime.UtcNow;
			RobloxDiscoveryChartDto[] charts = new[] { "top-trending", "up-and-coming" }.Select(sort => new RobloxDiscoveryChartDto(
				sort, null, "unavailable", "unknown", "provider_timeout", null, null,
				"https://apis.roblox.com/explore-api/v1/get-sort-content", 0, null, false, [])).ToArray();
			return Task.FromResult(new RobloxDiscoveryRunDto(id, "roblox", "roblox-charts-v1.0", "all", "all", now, now,
				"unavailable", charts, []));
		}
		public Task<RobloxDiscoveryRunDto?> ReadAsync(Guid id, CancellationToken token) => Task.FromResult(Saved);
		public Task<PagedResult<RobloxDiscoveryRunSummaryDto>> ListAsync(PageQuery query, CancellationToken token) => throw new NotSupportedException();
		public Task<JobLease?> ClaimAsync(string[] types, string? source, string owner, TimeSpan duration, CancellationToken token) => throw new NotSupportedException();
		public Task<bool> RenewAsync(Guid id, Guid token, TimeSpan duration, string? checkpoint, CancellationToken ct) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid id, Guid token, Guid? result, CancellationToken ct) => throw new NotSupportedException();
		public Task<bool> FailOrRetryAsync(Guid id, Guid token, string code, bool retry, TimeSpan delay, CancellationToken ct) => throw new NotSupportedException();
	}
}
