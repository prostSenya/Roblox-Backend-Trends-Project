using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class GoogleTrendsImportHttpTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private const string Path = "/api/v1/search-imports";
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ManualImportRoundTripsContextPointKindsAndStablePagesWithoutChangingScoresOrOldSnapshot()
	{
		await SeedAsync();
		await using var factory = new ConfiguredApiFactory(fixture.ConnectionString);
		using var client = factory.CreateClient();
		Guid oldId = await AnalyzeAsync(factory, client);
		string oldSnapshotJson = await client.GetStringAsync($"/api/v1/snapshots/{oldId}");
		GoogleTrendsImportRequestDto request = Request();
		using HttpResponseMessage created = await client.PostAsJsonAsync(Path + "/google-trends", request);
		Assert.Equal(HttpStatusCode.Created, created.StatusCode);
		Assert.Equal(Path + "/" + request.ImportId.ToString("D"), created.Headers.Location!.OriginalString);
		GoogleTrendsImportDto detail = (await created.Content.ReadFromJsonAsync<GoogleTrendsImportDto>())!;
		Assert.Equal("google_trends", detail.SourceId);
		Assert.Equal("manual_reported", detail.DataQuality);
		Assert.Equal("google_trends_web_relative_interest_v1", detail.MetricDefinition);
		Assert.Equal(request.Context, detail.Context);
		Assert.Equal(request.SourceUrl, detail.SourceUrl);
		Assert.Equal(request.ImportedBy, detail.ImportedBy);
		Assert.Equal(64, detail.RawCsvSha256.Length);
		Assert.Equal(64, detail.ContextHash.Length);
		GoogleTrendsImportSeriesDto series = Assert.Single(detail.Series);
		Assert.Equal(1, series.UniverseId);
		Assert.NotNull(series.GamePersistedAtUtc);
		Assert.Equal("search_term", series.QueryKind);
		Assert.Equal(30, series.Points.Count);
		Assert.Equal("low_volume_or_zero", series.Points[0].ValueKind);
		Assert.Equal(0m, series.Points[0].IndexValue);
		Assert.Equal("below_one", series.Points[1].ValueKind);
		Assert.Equal("<1", series.Points[1].RawValue);
		Assert.Null(series.Points[1].IndexValue);
		Assert.Equal("missing", series.Points[2].ValueKind);
		Assert.Null(series.Points[2].IndexValue);
		Assert.Equal(100m, series.Points[3].IndexValue);
		Assert.Equal(request.Context.RangeStartUtc, series.Points[0].WindowStartUtc);
		Assert.Equal(request.Context.RangeEndUtc, series.Points[^1].WindowEndUtc);
		Assert.All(series.Points, point => Assert.False(point.IsPartial));
		Assert.True(detail.ExpiresAtUtc <= detail.PersistedAtUtc.AddDays(45));

		using HttpResponseMessage replay = await client.PostAsJsonAsync(Path + "/google-trends", request);
		Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
		GoogleTrendsImportDto replayed = (await replay.Content.ReadFromJsonAsync<GoogleTrendsImportDto>())!;
		Assert.Equal(detail.PersistedAtUtc, replayed.PersistedAtUtc);
		Assert.Equal(detail.ExpiresAtUtc, replayed.ExpiresAtUtc);
		Assert.Equal(detail.ContextHash, replayed.ContextHash);
		GoogleTrendsImportDto fetched = (await client.GetFromJsonAsync<GoogleTrendsImportDto>(created.Headers.Location))!;
		Assert.Equal(detail.RawCsvSha256, fetched.RawCsvSha256);
		using HttpResponseMessage conflict = await client.PostAsJsonAsync(Path + "/google-trends", request with { ImportedBy = "Different researcher" });
		Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
		Assert.Contains("import_identity_conflict", await conflict.Content.ReadAsStringAsync());
		Assert.DoesNotContain("SELECT", await conflict.Content.ReadAsStringAsync(), StringComparison.Ordinal);

		using HttpResponseMessage second = await client.PostAsJsonAsync(Path + "/google-trends", request with { ImportId = Guid.NewGuid() });
		Assert.Equal(HttpStatusCode.Created, second.StatusCode);
		PagedResult<GoogleTrendsImportSummaryDto> all = (await client.GetFromJsonAsync<PagedResult<GoogleTrendsImportSummaryDto>>(Path))!;
		PagedResult<GoogleTrendsImportSummaryDto> firstPage = (await client.GetFromJsonAsync<PagedResult<GoogleTrendsImportSummaryDto>>(Path + "?page=1&pageSize=1"))!;
		PagedResult<GoogleTrendsImportSummaryDto> secondPage = (await client.GetFromJsonAsync<PagedResult<GoogleTrendsImportSummaryDto>>(Path + "?page=2&pageSize=1"))!;
		Assert.Equal(2, all.TotalCount);
		Assert.Equal(all.Items.Select(item => item.Id), firstPage.Items.Concat(secondPage.Items).Select(item => item.Id));
		Assert.All(all.Items, item => { Assert.Equal(1, item.SeriesCount); Assert.Equal(30, item.PointCount); });
		await using (var db = fixture.CreateContext())
		{
			Assert.Equal(2, await db.SearchImports.CountAsync());
			Assert.Empty(await db.ExternalObservations.ToArrayAsync());
			Assert.Empty(await db.ExternalEntities.ToArrayAsync());
		}
		Assert.Equal(oldSnapshotJson, await client.GetStringAsync($"/api/v1/snapshots/{oldId}"));
		Guid freshId = await AnalyzeAsync(factory, client);
		AnalysisSnapshotDto fresh = (await client.GetFromJsonAsync<AnalysisSnapshotDto>($"/api/v1/snapshots/{freshId}"))!;
		GameScoreExplanationDto score = Assert.Single(fresh.Explanation!.Games);
		Assert.Null(score.NormalizedComponents["search_interest"]);
		Assert.Null(score.NormalizedComponents["search_delta"]);
		Assert.Null(Assert.Single(fresh.Games).PopularityScore);
		Assert.Null(Assert.Single(fresh.Games).GrowthScore);
	}

	[Fact]
	public async Task MissingParentReturns404AndImportIsHiddenAtExactExpiryWithoutCleanup()
	{
		await using var factory = new ConfiguredApiFactory(fixture.ConnectionString);
		using var client = factory.CreateClient();
		GoogleTrendsImportRequestDto request = Request();
		Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Path + "/google-trends", request)).StatusCode);
		await SeedAsync();
		using HttpResponseMessage created = await client.PostAsJsonAsync(Path + "/google-trends", request);
		Assert.Equal(HttpStatusCode.Created, created.StatusCode);
		GoogleTrendsImportDto detail = (await created.Content.ReadFromJsonAsync<GoogleTrendsImportDto>())!;
		var atExpiry = new FixedClock(detail.ExpiresAtUtc);
		await using var expiredFactory = new ConfiguredApiFactory(fixture.ConnectionString, atExpiry);
		using var expiredClient = expiredFactory.CreateClient();
		Assert.Equal(HttpStatusCode.NotFound, (await expiredClient.GetAsync(Path + "/" + request.ImportId)).StatusCode);
		Assert.Empty((await expiredClient.GetFromJsonAsync<PagedResult<GoogleTrendsImportSummaryDto>>(Path))!.Items);
		await using var final = fixture.CreateContext(atExpiry);
		SearchImportRow row = await final.SearchImports.IgnoreQueryFilters().SingleAsync();
		Assert.Equal(detail.PersistedAtUtc, row.PersistedAtUtc);
		Assert.Equal(detail.ExpiresAtUtc, row.ExpiresAtUtc);
		Assert.Empty(await final.SearchImports.ToArrayAsync());
	}

	private async Task SeedAsync()
	{
		await using var db = fixture.CreateContext();
		db.Games.Add(new GameRow { UniverseId = 1, Name = "Fruit Tycoon", DeveloperName = "Fixture", FirstSeenAtUtc = DateTime.UtcNow });
		await db.SaveChangesAsync();
	}

	private static GoogleTrendsImportRequestDto Request()
	{
		DateTime now = DateTime.UtcNow;
		DateTime end = now.Date;
		DateTime start = end.AddDays(-30);
		string[] values = ["0", "<1", "", "100"];
		string csv = "Day,Fruit Tycoon\n" + string.Join('\n', Enumerable.Range(0, 30)
			.Select(day => start.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "," + (day < values.Length ? values[day] : "50")));
		return new(Guid.NewGuid(), csv, "https://trends.google.com/trends/explore?q=Fruit%20Tycoon", now, "Fixture researcher", false,
			new(start, end, "", "UTC", "web", 0, true), [new(1, "Fruit Tycoon", 1, "search_term", "Fruit Tycoon")]);
	}

	private static async Task<Guid> AnalyzeAsync(ConfiguredApiFactory factory, HttpClient client)
	{
		using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/analysis/jobs",
			new AnalysisJobRequestDto("30d", ["roblox", "google_trends"], [], [], new([1], null, null), "normal"));
		Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
		Guid id = (await response.Content.ReadFromJsonAsync<JobAcceptedDto>())!.JobId;
		await using var scope = factory.Services.CreateAsyncScope();
		JobLease lease = (await scope.ServiceProvider.GetRequiredService<IJobQueue>().ClaimAsync(["analysis"], null,
			"search-import-http-fixture", TimeSpan.FromMinutes(2), default))!;
		Assert.Equal(id, lease.JobId);
		Assert.True(await scope.ServiceProvider.GetRequiredService<AnalysisJobHandler>().ExecuteAsync(lease, default));
		return id;
	}

	private sealed class FixedClock(DateTime utc) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(utc);
	}

	private sealed class ConfiguredApiFactory(string connection, TimeProvider? clock = null) : WebApplicationFactory<Program>
	{
		protected override void ConfigureWebHost(IWebHostBuilder builder)
		{
			builder.UseEnvironment("Development");
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", connection);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			builder.ConfigureLogging(logging => logging.ClearProviders());
			if (clock is not null)
			{
				builder.ConfigureServices(services =>
				{
					services.RemoveAll<TimeProvider>();
					services.AddSingleton(clock);
				});
			}
		}
	}
}
