using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class DiscoveryRunGamesQueryTests(DevelopmentApiFactory factory) : IClassFixture<DevelopmentApiFactory>
{
	private static readonly Guid RunId = Guid.Parse("11111111-2222-3333-4444-555555555555");

	[Fact]
	public async Task NameSearchIsTrimmedCaseInsensitiveAndAppliedBeforeEveryPage()
	{
		var storage = new RunStorage();
		await using var app = CreateApplication(storage);
		using var client = app.CreateClient();
		for (int page = 1; page <= 3; page++)
		{
			var result = await ReadAsync(client, $"search=%20bEtA%20&pageSize=1&page={page}");
			Assert.Equal(2, result.TotalCount);
			Assert.Equal(page == 1 ? [10L] : page == 2 ? [20L] : Array.Empty<long>(), result.Items.Select(game => game.UniverseId));
		}
	}

	[Theory]
	[InlineData("ccu_desc", 10L, 2L, 50L, 30L, 20L, 40L)]
	[InlineData("ccu_asc", 20L, 30L, 2L, 50L, 10L, 40L)]
	public async Task CcuOrderingUsesFirstNonNullImmutableValueNullLastAndStableIdAcrossPages(string sort, params long[] expected)
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		for (int page = 1; page <= 3; page++)
		{
			var result = await ReadAsync(client, $"sortBy={sort}&pageSize=2&page={page}");
			Assert.Equal(6, result.TotalCount);
			Assert.Equal(expected.Skip((page - 1) * 2).Take(2), result.Items.Select(game => game.UniverseId));
		}
	}

	[Theory]
	[InlineData("sortBy=top_position", 2L, 30L, 40L, 10L, 50L, 20L)]
	[InlineData("sortBy=up_position", 20L, 10L, 50L, 2L, 30L, 40L)]
	[InlineData("sortBy=collection_position&sourceSortId=trending-in-strategy", 30L, 40L, 10L, 2L)]
	[InlineData("sortBy=collection_position", 2L, 10L, 20L, 30L, 40L, 50L)]
	public async Task CollectionRanksRemainDistinctAndMissingRanksStayLast(string query, params long[] expected)
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		var result = await ReadAsync(client, query);
		Assert.Equal(expected, result.Items.Select(game => game.UniverseId));
	}

	[Fact]
	public async Task NameOrderUsesRussianCollationAndRemainsPaged()
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		var result = await ReadAsync(client, "sortBy=name&pageSize=3");
		Assert.Equal(new[] { 40L, 2L, 50L }, result.Items.Select(game => game.UniverseId));
		var second = await ReadAsync(client, "sortBy=name&pageSize=3&page=2");
		Assert.Equal(new[] { 10L, 20L, 30L }, second.Items.Select(game => game.UniverseId));
	}

	[Fact]
	public async Task BothGeneralIntersectionIsAppliedBeforeSortAndPaging()
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		long[] expected = [10, 2, 50];
		for (int page = 1; page <= 3; page++)
		{
			var result = await ReadAsync(client, $"bothGeneral=true&sortBy=ccu_desc&pageSize=1&page={page}");
			Assert.Equal(3, result.TotalCount);
			Assert.Equal(expected[page - 1], Assert.Single(result.Items).UniverseId);
		}
		var selected = await ReadAsync(client, "bothGeneral=true&sortBy=collection_position&sourceSortId=trending-in-strategy");
		Assert.Equal(new[] { 2L, 10L }, selected.Items.Select(game => game.UniverseId));
	}

	[Fact]
	public async Task InvalidQueriesAreRejectedBeforeStorage()
	{
		var storage = new RunStorage();
		await using var app = CreateApplication(storage);
		using var client = app.CreateClient();
		foreach (string query in new[] { "sortBy=invalid", "sortBy=CCU_DESC", "sortBy=", "bothGeneral=1", "bothGeneral=maybe",
			"page=0", "pageSize=101", "search=" + new string('a', 257), "sourceSortId=" + new string('a', 129), "genreL1=" + new string('a', 513) })
		{
			using var response = await client.GetAsync($"/api/v1/roblox/discovery/runs/{RunId:D}/games?{query}");
			Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
			Assert.Equal(0, storage.ReadCalls);
		}
	}

	[Fact]
	public async Task IdSubstringSearchIncludesMatchesBeyondTheFirstPage()
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		long[][] expected = [[10, 20], [30, 40], [50]];
		for (int page = 1; page <= 3; page++)
		{
			var result = await ReadAsync(client, $"search=0&pageSize=2&page={page}");
			Assert.Equal(5, result.TotalCount);
			Assert.Equal(expected[page - 1], result.Items.Select(game => game.UniverseId));
		}
	}

	[Fact]
	public async Task OldDefaultAndCombinedFiltersRemainCompatible()
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		foreach (string query in new[] { "", "sortBy=universe_id&bothGeneral=false", "search=%20%20" })
		{
			var all = await ReadAsync(client, query);
			Assert.Equal(new[] { 2L, 10L, 20L, 30L, 40L, 50L }, all.Items.Select(game => game.UniverseId));
		}
		var combined = await ReadAsync(client, "search=a&sourceSortId=top-trending&genreL1=Strategy&sortBy=ccu_desc");
		Assert.Equal(3, combined.TotalCount);
		Assert.Equal(new[] { 10L, 2L, 50L }, combined.Items.Select(game => game.UniverseId));
		Assert.Empty((await ReadAsync(client, "search=" + new string('a', 256))).Items);
		using var missing = await client.GetAsync($"/api/v1/roblox/discovery/runs/{Guid.Empty:D}/games?search=beta&sortBy=ccu_desc&bothGeneral=true");
		Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
	}

	[Fact]
	public async Task RootPlaceUsesTheFirstSubsequentNonNullPersistedChartFact()
	{
		await using var app = CreateApplication(new RunStorage());
		using var client = app.CreateClient();
		var result = await ReadAsync(client, "search=beta&pageSize=1");
		RobloxDiscoveryUniqueGameDto game = Assert.Single(result.Items);
		Assert.Equal(10, game.UniverseId);
		Assert.Equal(987, game.RootPlaceId);
	}

	private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateApplication(RunStorage storage) =>
		factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IRobloxDiscoveryJobs>();
			services.AddSingleton<IRobloxDiscoveryJobs>(new RobloxDiscoveryJobs(storage, storage, storage));
		}));

	private static async Task<PagedResult<RobloxDiscoveryUniqueGameDto>> ReadAsync(HttpClient client, string query)
	{
		using var response = await client.GetAsync($"/api/v1/roblox/discovery/runs/{RunId:D}/games?{query}");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		return (await response.Content.ReadFromJsonAsync<PagedResult<RobloxDiscoveryUniqueGameDto>>())!;
	}

	private static RobloxDiscoveryRunDto Fixture()
	{
		DateTime now = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
		RobloxDiscoveryChartDto Chart(string sort, params RobloxDiscoveryGameDto[] games) => new(sort, sort,
			"available", "returned_slice_no_pagination", null, "country=all,device=all", now,
			"https://apis.roblox.com/explore-api/v1/get-sort-content", 1, null, false, games,
			sort == "trending-in-strategy" ? "genre" : "general", sort == "trending-in-strategy" ? "Strategy" : null);
		RobloxDiscoveryGameDto Game(long id, string name, int position, long? ccu) => new(id, id + 100,
			position, name, ccu, 10, 0, "Strategy", false);
		return new(RunId, "roblox", "roblox-charts-v1.0", "all", "all", now, now, "completed",
		[
			Chart("top-trending", Game(30, "Zulu", 2, 10), Game(10, "Beta", 4, null) with { RootPlaceId = null },
				Game(2, "Alpha", 1, 20), Game(40, "Янтарь", 3, null), Game(50, "alpha extra", 5, 20)),
			Chart("up-and-coming", Game(10, "Beta replacement", 2, 30) with { RootPlaceId = 987 }, Game(2, "Alpha later", 4, 999),
				Game(20, "Beta only", 1, 5), Game(50, "alpha extra later", 3, 20)),
			Chart("trending-in-strategy", Game(30, "Zulu", 1, 500), Game(2, "Alpha", 4, 500),
				Game(40, "Янтарь", 2, null), Game(10, "Beta", 3, 777))
		], [2, 10, 20, 30, 40, 50]);
	}

	/// <summary>Only the external persistence ports are replaced; the HTTP/use-case/query path is real.</summary>
	private sealed class RunStorage : IRobloxDiscoveryRunStore, IJobQueue, IJobReader
	{
		public int ReadCalls { get; private set; }
		public Task<RobloxDiscoveryRunDto?> ReadAsync(Guid id, CancellationToken token)
		{
			ReadCalls++;
			return Task.FromResult<RobloxDiscoveryRunDto?>(id == RunId ? Fixture() : null);
		}
		public Task<bool> SaveAndCompleteAsync(Guid id, Guid lease, RobloxDiscoveryRunDto run, CancellationToken token) => throw new NotSupportedException();
		public Task<PagedResult<RobloxDiscoveryRunSummaryDto>> ListAsync(PageQuery page, CancellationToken token) => throw new NotSupportedException();
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken token) => throw new NotSupportedException();
		public Task<JobInfo?> GetAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
		public Task<JobLease?> ClaimAsync(string[] types, string? source, string owner, TimeSpan duration, CancellationToken token) => throw new NotSupportedException();
		public Task<bool> RenewAsync(Guid id, Guid lease, TimeSpan duration, string? checkpoint, CancellationToken token) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid id, Guid lease, Guid? result, CancellationToken token) => throw new NotSupportedException();
		public Task<bool> FailOrRetryAsync(Guid id, Guid lease, string code, bool retry, TimeSpan delay, CancellationToken token) => throw new NotSupportedException();
	}
}
