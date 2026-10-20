using System.Net;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RobloxGenreDiscoveryTests
{
	[Fact]
	public void CatalogHas17GenresAndValidatedImmutablePlan()
	{
		var catalog = RobloxGenreCatalog.Read();
		Assert.Equal(17, catalog.Genres.Count);
		Assert.Equal(16, catalog.Sorts.Count);
		Assert.Equal(3, catalog.Genres.Count(item => item.Status == "not_observed"));
		Assert.Equal(14, catalog.Sorts.Count(item => item.Kind == "genre"));
		Assert.True(RobloxDiscoveryPlan.TryParse(RobloxDiscoveryJobs.GenrePayload, out var plan));
		Assert.Equal(2, plan.Version);
		Assert.Equal(16, plan.SortIds.Count);
		Assert.True(RobloxDiscoveryPlan.TryParse(RobloxDiscoveryJobs.Payload, out plan));
		Assert.Equal(1, plan.Version);
		string invalid = RobloxDiscoveryJobs.GenrePayload.Replace("trending-in-strategy", "trending-in-unknown");
		Assert.False(RobloxDiscoveryPlan.TryParse(invalid, out _));
		Assert.False(RobloxDiscoveryPlan.TryParse(RobloxDiscoveryJobs.GenrePayload.Replace("\"all\"", "\"us\""), out _));
	}

	[Fact]
	public async Task GenreOnlyUniverseAndAllSourceMembershipsSurvivePagedCatalogAsync()
	{
		int catalogPages = 0;
		using var client = Client(request =>
		{
			string path = request.RequestUri!.AbsolutePath;
			if (path.EndsWith("get-sorts", StringComparison.Ordinal))
			{
				catalogPages++;
				bool secondPage = request.RequestUri.Query.Contains("sortsPageToken=second", StringComparison.Ordinal);
				IEnumerable<RobloxDiscoverySortDto> subset = secondPage ? RobloxGenreCatalog.Sorts.Skip(8) : RobloxGenreCatalog.Sorts.Take(8);
				return Json(new { sorts = subset.Select(item => new { sortId = item.SortId }), nextSortsPageToken = secondPage ? null : "second" });
			}
			string sort = Sort(request);
			long id = sort == "trending-in-strategy" ? 9999 : sort == "top-trending" ? 10 : 42;
			return Json(new { sortId = sort, appliedFilters = "country=all,device=all,age=all", games = new[]
			{
				new { universeId = id, rootPlaceId = id + 1, name = $"Game {id}", genreL1 = "Strategy", genreL2 = "Real-time Strategy" }
			} });
		});
		var run = await new RobloxChartsSourceAdapter(client, TimeProvider.System)
			.DiscoverAsync(Guid.NewGuid(), RobloxDiscoveryPlan.Genre, default);
		Assert.Equal("completed", run.Status);
		Assert.Equal(2, catalogPages);
		Assert.Equal(16, run.Charts.Count);
		Assert.Contains(9999L, run.UniverseIds);
		Assert.DoesNotContain(9999L, run.Charts.Take(2).SelectMany(chart => chart.Games).Select(game => game.UniverseId));
		Assert.Equal("genre", run.Charts.Single(chart => chart.SortId == "trending-in-strategy").Kind);
		var paged = RobloxDiscoveryGames.Read(run, new PageQuery(1, 100), null, null);
		var unique = Assert.Single(paged.Items.Where(game => game.UniverseId == 42));
		Assert.Equal(14, unique.Memberships.Count);
		Assert.Equal("Strategy", unique.GenreL1);
		Assert.Single(RobloxDiscoveryGames.Read(run, new PageQuery(), "trending-in-strategy", null).Items);
		Assert.Empty(RobloxDiscoveryGames.Read(run, new PageQuery(), "trending-in-strategy", "Adventure").Items);
	}

	[Fact]
	public async Task RateLimitOrBrokenCatalogRetainsOtherSortsAndEvidenceAsync()
	{
		using var client = Client(request => request.RequestUri!.AbsolutePath.EndsWith("get-sorts", StringComparison.Ordinal)
			? Json(new { sorts = new[] { new { sortId = "top-trending" } }, nextSortsPageToken = "loop" })
			: request.RequestUri.Query.Contains("sortId=trending-in-action", StringComparison.Ordinal)
				? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("") }
				: Json(new { sortId = Sort(request), appliedFilters = "country=all,device=all", games = new[] { new { universeId = 7, name = "Seven" } } }));
		var run = await new RobloxChartsSourceAdapter(client, TimeProvider.System)
			.DiscoverAsync(Guid.NewGuid(), RobloxDiscoveryPlan.Genre, default);
		Assert.Equal("partial", run.Status);
		Assert.NotNull(run.CatalogAudit);
		Assert.Equal("partial", run.CatalogAudit.Status);
		Assert.Contains(run.Charts, chart => chart.ReasonCode == "rate_limited");
		Assert.Contains(7L, run.UniverseIds);
		Assert.All(run.Charts, chart => Assert.False(chart.CanConfirmAbsence));
	}

	[Fact]
	public async Task CatalogOverflowKeeps256ObservedSortsAndReturnsPersistablePartialAuditAsync()
	{
		string[] sortIds = [.. RobloxGenreCatalog.Sorts.Select(sort => sort.SortId),
			.. Enumerable.Range(0, 241).Select(i => $"extra-sort-{i}")];
		using var client = Client(request => request.RequestUri!.AbsolutePath.EndsWith("get-sorts", StringComparison.Ordinal)
			? Json(new { sorts = sortIds.Select(sortId => new { sortId }) })
			: Json(new { sortId = Sort(request), appliedFilters = "country=all,device=all", games = Array.Empty<object>() }));
		var run = await new RobloxChartsSourceAdapter(client, TimeProvider.System)
			.DiscoverAsync(Guid.NewGuid(), RobloxDiscoveryPlan.Genre, default);
		Assert.Equal("partial", run.Status);
		Assert.NotNull(run.CatalogAudit);
		Assert.Equal("partial", run.CatalogAudit.Status);
		Assert.Equal("catalog_sort_limit_reached", run.CatalogAudit.ReasonCode);
		Assert.Equal(256, run.CatalogAudit.SortsObserved);
		Assert.Equal(16, run.CatalogAudit.ConfirmedSortIds.Count);
		Assert.Equal(16, run.Charts.Count);
	}

	[Fact]
	public void ConflictIsNotSilentlyOverwrittenAndGenreFiltersAreSeparate()
	{
		DateTime now = DateTime.UtcNow;
		var charts = new[]
		{
			new RobloxDiscoveryChartDto("top-trending", "Trending", "available", "returned_slice_no_pagination", null,
				"country=all,device=all", now, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1, null, false,
				[new(1, 11, 1, "A", 2, 1, 1, "RPG", false)]),
			new RobloxDiscoveryChartDto("trending-in-strategy", "Strategy", "available", "returned_slice_no_pagination", null,
				"country=all,device=all", now, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1, null, false,
				[new(1, 11, 2, "A", 2, 1, 1, "Action", false)], "genre", "Strategy")
		};
		var run = new RobloxDiscoveryRunDto(Guid.NewGuid(), "roblox", "roblox-charts-v1.0", "all", "all", now, now,
			"completed", charts, [1]);
		var game = Assert.Single(RobloxDiscoveryGames.Read(run, new PageQuery(), null, null).Items);
		Assert.Equal("RPG", game.GenreL1);
		Assert.True(game.GenreConflict);
		Assert.Equal(2, game.Memberships.Count);
		Assert.Empty(RobloxDiscoveryGames.Read(run, new PageQuery(), null, "Strategy").Items);
	}

	private static string Sort(HttpRequestMessage request) => request.RequestUri!.Query.Split('&')
		.Single(part => part.Contains("sortId=", StringComparison.Ordinal)).Split('=')[1];
	private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
	{
		Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
	};
	private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> callback) => new(new Handler(callback));
	private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> callback) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(callback(request));
	}
}
