using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ApiPipelineTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ConfiguredApiReportsReadyAndReturnsEmptyCatalogWithValidatedInputs()
	{
		await using var factory = new ApiFactory(fixture.ConnectionString);
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
		var games = await client.GetFromJsonAsync<PagedResult<GameListItemDto>>("/api/v1/games");
		Assert.NotNull(games);
		Assert.Empty(games.Items);
		Assert.Equal(0, games.TotalCount);
		Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/games?pageSize=1000")).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/games/-1/collections", null)).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/analysis/jobs", Request() with { SourceIds = [] })).StatusCode);
		var sources = await client.GetFromJsonAsync<SourceCapabilityDto[]>("/api/v1/sources");
		Assert.NotNull(sources);
		Assert.Contains(sources, source => source.SourceId == "roblox" && source.Availability == "available");
		Assert.Contains(sources, source => source.SourceId == "tiktok" && source.Availability == "manual");
		Assert.Contains(sources, source => source.SourceId == "youtube" && source.Availability == "unavailable");
	}

	[Fact]
	public async Task HttpCollectionThenAnalysisPersistsResultsAndHidesExpiredDataBeforeCleanup()
	{
		await using var factory = new ApiFactory(fixture.ConnectionString);
		using var client = factory.CreateClient();
		using var collectionResponse = await client.PostAsync("/api/v1/games/123/collections", null);
		Assert.Equal(HttpStatusCode.Accepted, collectionResponse.StatusCode);
		var collection = Assert.IsType<JobAcceptedDto>(await collectionResponse.Content.ReadFromJsonAsync<JobAcceptedDto>());
		Assert.Equal($"/api/v1/collection/jobs/{collection.JobId}", collectionResponse.Headers.Location?.OriginalString);
		Assert.Equal("queued", (await client.GetFromJsonAsync<CollectionJobStatusDto>(collectionResponse.Headers.Location))!.Status);
		await using (var scope = factory.Services.CreateAsyncScope())
		{
			var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
			var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "test-collection", TimeSpan.FromMinutes(1), default));
			Assert.Equal(collection.JobId, lease.JobId);
			var handler = scope.ServiceProvider.GetRequiredService<CollectionJobHandler>();
			Assert.True(await handler.ExecuteAsync(lease, default));
			Assert.False(await handler.ExecuteAsync(lease, default));
			Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<TrendsDbContext>().GameObservations.CountAsync());
		}
		Assert.Equal("completed", (await client.GetFromJsonAsync<CollectionJobStatusDto>(collectionResponse.Headers.Location))!.Status);
		var details = Assert.IsType<GameDetailsDto>(await client.GetFromJsonAsync<GameDetailsDto>("/api/v1/games/123"));
		Assert.Equal("Fixture game", details.Game.Name);
		Assert.Equal(7, details.Game.CcuNow);
		Assert.Equal(7, Assert.Single((await client.GetFromJsonAsync<PagedResult<GameListItemDto>>("/api/v1/games"))!.Items).CcuNow);
		Assert.Equal(2, details.ObservationsSummary.Length);
		Assert.Contains(details.ObservationsSummary, metric => metric.MetricKey == "ccu" && metric.LatestValue == 7);
		Assert.Contains(details.ObservationsSummary, metric => metric.MetricKey == "visits" && metric.LatestValue == 1000);
		using var analysisResponse = await client.PostAsJsonAsync("/api/v1/analysis/jobs", Request());
		Assert.Equal(HttpStatusCode.Accepted, analysisResponse.StatusCode);
		var accepted = Assert.IsType<JobAcceptedDto>(await analysisResponse.Content.ReadFromJsonAsync<JobAcceptedDto>());
		Assert.Equal($"/api/v1/analysis/jobs/{accepted.JobId}", analysisResponse.Headers.Location?.OriginalString);
		await using (var scope = factory.Services.CreateAsyncScope())
		{
			var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
			var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null, "test-analysis", TimeSpan.FromMinutes(1), default));
			Assert.Equal(accepted.JobId, lease.JobId);
			Assert.True(await scope.ServiceProvider.GetRequiredService<AnalysisJobHandler>().ExecuteAsync(lease, default));
			Assert.False(await queue.CompleteAsync(lease.JobId, lease.LeaseToken, Guid.NewGuid(), default));
		}
		var status = Assert.IsType<AnalysisJobStatusDto>(await client.GetFromJsonAsync<AnalysisJobStatusDto>(analysisResponse.Headers.Location));
		Assert.Equal("completed", status.Status);
		Assert.NotNull(status.SnapshotId);
		var snapshotPath = $"/api/v1/snapshots/{status.SnapshotId}";
		var snapshot = Assert.IsType<AnalysisSnapshotDto>(await client.GetFromJsonAsync<AnalysisSnapshotDto>(snapshotPath));
		Assert.NotNull(snapshot.Explanation);
		Assert.Single(snapshot.Games);
		Assert.Equal(123, snapshot.Games[0].UniverseId);
		Assert.Equal("insufficient_history", snapshot.Games[0].Phase);
		Assert.Null(snapshot.Games[0].PopularityScore);
		var repeated = await client.GetFromJsonAsync<AnalysisSnapshotDto>(snapshotPath);
		Assert.Equal(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(repeated));
		await using (var db = fixture.CreateContext())
		{
			foreach (var table in new[] { "snapshot_rows", "analysis_snapshots", "games", "game_observations", "jobs" })
			{
				var sql = $"UPDATE {table} SET persisted_at_utc = statement_timestamp() - INTERVAL '1104 hours', expires_at_utc = statement_timestamp() - INTERVAL '24 hours'";
				await db.Database.ExecuteSqlRawAsync(sql);
			}
			Assert.Single(await db.Games.IgnoreQueryFilters().ToListAsync());
			Assert.Single(await db.AnalysisSnapshots.IgnoreQueryFilters().ToListAsync());
		}
		Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/games/123")).StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(collectionResponse.Headers.Location)).StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(analysisResponse.Headers.Location)).StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(snapshotPath)).StatusCode);
		Assert.Empty((await client.GetFromJsonAsync<PagedResult<GameListItemDto>>("/api/v1/games"))!.Items);
	}

	[Fact]
	public async Task SourceFailureHasDiagnosticStatusWhileIndependentAnalysisCompletes()
	{
		await using var factory = new ApiFactory(fixture.ConnectionString, unavailableSource: true);
		using var client = factory.CreateClient();
		using var response = await client.PostAsync("/api/v1/games/123/collections", null);
		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		await using (var scope = factory.Services.CreateAsyncScope())
		{
			var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
			var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "test-failure", TimeSpan.FromMinutes(1), default));
			var failure = await Assert.ThrowsAsync<JobExecutionException>(() => scope.ServiceProvider.GetRequiredService<CollectionJobHandler>().ExecuteAsync(lease, default));
			Assert.Equal("manual_access_required", failure.Code);
			Assert.True(await queue.FailOrRetryAsync(lease.JobId, lease.LeaseToken, failure.Code, failure.Retryable, TimeSpan.Zero, default));
		}
		var status = Assert.IsType<CollectionJobStatusDto>(await client.GetFromJsonAsync<CollectionJobStatusDto>(response.Headers.Location));
		Assert.Equal("failed", status.Status);
		Assert.Equal("manual_access_required", status.ErrorCode);
		using var analysis = await client.PostAsJsonAsync("/api/v1/analysis/jobs", Request());
		Assert.Equal(HttpStatusCode.Accepted, analysis.StatusCode);
		await using (var scope = factory.Services.CreateAsyncScope())
		{
			var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
			var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null, "test-independent", TimeSpan.FromMinutes(1), default));
			Assert.True(await scope.ServiceProvider.GetRequiredService<AnalysisJobHandler>().ExecuteAsync(lease, default));
		}
		Assert.Equal("completed", (await client.GetFromJsonAsync<AnalysisJobStatusDto>(analysis.Headers.Location))!.Status);
		Assert.Empty((await client.GetFromJsonAsync<PagedResult<GameListItemDto>>("/api/v1/games"))!.Items);
	}

	[Fact]
	public async Task UnconfiguredApiReturnsUnavailableWithoutAcceptingPhantomCollectionJobs()
	{
		await using var factory = new ApiFactory(null);
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync($"/api/v1/collection/jobs/{Guid.NewGuid()}")).StatusCode);
		using var response = await client.PostAsync("/api/v1/games/123/collections", null);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		Assert.Null(response.Headers.Location);
		using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		Assert.Equal(503, problem.RootElement.GetProperty("status").GetInt32());
		Assert.False(problem.RootElement.TryGetProperty("jobId", out _));
	}

	[Fact]
	public async Task BrokenDatabaseConnectionReturnsSafeServiceUnavailableProblem()
	{
		var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString)
		{
			Host = "127.0.0.1", Port = 1, Timeout = 1, CommandTimeout = 1, Pooling = false
		};
		await using var factory = new ApiFactory(connection.ConnectionString);
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/games");
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		var body = await response.Content.ReadAsStringAsync();
		Assert.DoesNotContain("Npgsql", body, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("127.0.0.1", body);
		Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
		if (string.IsNullOrEmpty(connection.Password) == false)
		{
			Assert.False(body.Contains(connection.Password, StringComparison.Ordinal));
		}
		using var problem = JsonDocument.Parse(body);
		Assert.Equal("persistence_unavailable", problem.RootElement.GetProperty("code").GetString());
		Assert.Equal(503, problem.RootElement.GetProperty("status").GetInt32());
	}

	private static AnalysisJobRequestDto Request() => new("7d", ["roblox"], [], [], new([123], null, null), "normal");

	private sealed class ApiFactory(string? connection, bool unavailableSource = false) : WebApplicationFactory<Program>
	{
		protected override void ConfigureWebHost(IWebHostBuilder builder)
		{
			builder.UseEnvironment("Development");
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", connection ?? string.Empty);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			builder.UseSetting("Sources:YouTube:ApiKey", string.Empty);
			builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["ConnectionStrings:Trends"] = connection ?? string.Empty,
				["ConnectionStrings:Redis"] = string.Empty,
				["Sources:YouTube:ApiKey"] = string.Empty
			}));
			builder.ConfigureLogging(logging => logging.ClearProviders());
			builder.ConfigureServices(services =>
			{
				services.RemoveAll<ITrendSourceAdapter>();
				services.AddSingleton<ITrendSourceAdapter>(new FixtureSource(unavailableSource));
			});
		}
	}

	private sealed class FixtureSource(bool unavailable) : ITrendSourceAdapter
	{
		public string SourceId => "roblox";

		public Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Assert.Equal("123", Assert.Single(request.ExternalEntityIds));
			return Task.FromResult(unavailable
				? new SourceBatch<SourceEntity>(SourceAvailability.Manual, [], null, "manual_access_required")
				: new(SourceAvailability.Available, [new("123", "game", "Fixture game", null, "Fixture developer", 321)], null, null));
		}

		public Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Assert.Equal("123", Assert.Single(request.ExternalEntityIds));
			var now = DateTime.UtcNow;
			return Task.FromResult(new SourceBatch<ObservationDto>(SourceAvailability.Available,
			[
				new("roblox", "123", "game", "visits", 1000, "count", now, now, now, now, null, null, "observed", "fixture", "test-v1"),
				new("roblox", "123", "game", "ccu", 7, "concurrent_players", now, now, now, now, null, null, "observed", "fixture", "test-v1")
			], null, null));
		}
	}
}
