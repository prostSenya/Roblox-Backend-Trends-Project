using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;
using Xunit.Abstractions;

namespace Roblox.Trends.Persistence.Tests;

public sealed class SchedulerControlAndCatalogBrowseTests(PostgresFixture fixture, ITestOutputHelper output)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SchedulerControlsAreDurableAndRejectStaleUiRevision()
    {
        await using var first = fixture.CreateContext();
        var store = new PostgresSchedulerControl(first);
        var before = await store.ReadAsync(default);
        Assert.True(before.ChartsDiscoveryEnabled);
        Assert.True(before.ChartsMeasurementsEnabled);
        var paused = await store.TryUpdateAsync(new SchedulerControlUpdate(false, false, false,
            false, before.Revision), default);
        Assert.NotNull(paused);
        Assert.Equal(before.Revision + 1, paused.Revision);
        Assert.False(paused.ChartsMeasurementsEnabled);
        Assert.Null(await store.TryUpdateAsync(new SchedulerControlUpdate(true, true, true,
            true, before.Revision), default));
        await using var reconnected = fixture.CreateContext();
        var persisted = await new PostgresSchedulerControl(reconnected).ReadAsync(default);
        Assert.Equal(paused, persisted);
    }

    [Fact]
    public async Task CatalogFilterDoesNotManufactureRisingCandidatesWithoutObservations()
    {
        await using var db = fixture.CreateContext();
        var browser = new PostgresDiscoveryCatalogBrowser(db, TimeProvider.System);
        var empty = await browser.BrowseAsync(new DiscoveryBrowseFilter("all", 50, "rising",
            "ccu_growth"), default);
        Assert.Empty(empty.Items);
        Assert.Equal(0, empty.Total);
        DateTime now = DateTime.UtcNow;
        var catalog = new PostgresDiscoveryCatalog(db);
        await catalog.IngestAsync([
            new DiscoveryOrigin(910001, "roblox_charts", new string('a', 64), now,
                "{\"Name\":\"Fixture\",\"Genre\":\"Adventure\"}")
        ], now.AddDays(2), default);
        var unknown = await browser.BrowseAsync(new DiscoveryBrowseFilter(), default);
        Assert.Equal(1, unknown.Total);
        Assert.Single(unknown.Items);
        Assert.Equal("undetermined", unknown.Items[0].Qualification);
        Assert.Equal(910001, unknown.Items[0].UniverseId);
        var noFalseRising = await browser.BrowseAsync(new DiscoveryBrowseFilter("all", 50,
            "rising", "ccu_growth", 2, 25), default);
        Assert.Empty(noFalseRising.Items);
        Assert.Equal(0, noFalseRising.Total);
    }

	[Theory]
	[InlineData("ccu_growth")]
	[InlineData("latest_ccu")]
	[InlineData("visits_rate")]
	[InlineData("last_seen")]
	[InlineData("first_seen")]
	[InlineData("universe_id")]
	public async Task AllSixCatalogOrdersAreGlobalStableAndPreservedThroughHttpPages(string sort)
	{
		CatalogSample[] samples = await SeedSortSamplesAsync();
		CatalogSample[] expected = Order(samples, sort);
		await using var db = fixture.CreateContext();
		var reader = new PostgresDiscoveryCatalogBrowser(db, TimeProvider.System);
		DiscoveryBrowsePage all = await reader.BrowseAsync(new(SortBy: sort, PageSize: 100), default);
		Assert.Equal(samples.Length, all.Total);
		Assert.Equal(expected.Select(item => item.Id), all.Items.Select(item => item.UniverseId));
		foreach (DiscoveryBrowseItem item in all.Items)
		{
			CatalogSample sample = samples.Single(candidate => candidate.Id == item.UniverseId);
			Assert.Equal(sample.Name, item.Name);
			Assert.Equal(sample.Ccu, item.LatestCcu);
			Assert.Equal(sample.VisitsRate, item.VisitsPerDay);
			if (sample.Growth is { } growth)
			{
				Assert.NotNull(item.CcuGrowthPercent);
				Assert.InRange(item.CcuGrowthPercent.Value, growth - 0.000001m, growth + 0.000001m);
			}
			else
			{
				Assert.Null(item.CcuGrowthPercent);
			}
		}

		await using var factory = new BrowseApiFactory(fixture.ConnectionString);
		using HttpClient client = factory.CreateClient();
		List<long> combined = [];
		for (int page = 1; page <= 4; page++)
		{
			DiscoveryBrowsePage actual = Assert.IsType<DiscoveryBrowsePage>(await client.GetFromJsonAsync<DiscoveryBrowsePage>(
				$"/api/v1/roblox/discovery/candidates/search?sortBy={sort}&page={page}&pageSize=25"));
			Assert.Equal(samples.Length, actual.Total);
			Assert.Equal(sort, actual.Filter.SortBy);
			Assert.Equal(page, actual.Filter.Page);
			Assert.Equal(25, actual.Filter.PageSize);
			long[] ids = actual.Items.Select(item => item.UniverseId).ToArray();
			Assert.Equal(expected.Skip((page - 1) * 25).Take(25).Select(item => item.Id), ids);
			combined.AddRange(ids);
			output.WriteLine($"{sort}, HTTP page {page}, total {actual.Total}: {string.Join(',', ids)}");
		}
		Assert.Equal(expected.Select(item => item.Id), combined);
		Assert.Equal(samples.Length, combined.Distinct().Count());
		DiscoveryBrowsePage repeated = Assert.IsType<DiscoveryBrowsePage>(await client.GetFromJsonAsync<DiscoveryBrowsePage>(
			$"/api/v1/roblox/discovery/candidates/search?sortBy={sort}&page=2&pageSize=25"));
		Assert.Equal(expected.Skip(25).Take(25).Select(item => item.Id), repeated.Items.Select(item => item.UniverseId));

		// A filter changes the global cohort before sorting/paging, rather than
		// removing rows from an already selected page or preserving its old total.
		CatalogSample[] filtered = Order(samples.Where(item => item.Ccu >= 100), sort);
		Assert.True(filtered.Length > 25);
		DiscoveryBrowsePage filteredSecond = Assert.IsType<DiscoveryBrowsePage>(await client.GetFromJsonAsync<DiscoveryBrowsePage>(
			$"/api/v1/roblox/discovery/candidates/search?sortBy={sort}&minCcu=100&page=2&pageSize=25"));
		Assert.Equal(filtered.Length, filteredSecond.Total);
		Assert.Equal(filtered.Skip(25).Take(25).Select(item => item.Id), filteredSecond.Items.Select(item => item.UniverseId));
		output.WriteLine($"{sort}, filtered global total {filtered.Length}; all pages/ties/null/zero/name projection PASS.");
	}

	private static CatalogSample[] Order(IEnumerable<CatalogSample> samples, string sort) => (sort switch
	{
		"ccu_growth" => samples.OrderByDescending(item => item.Growth).ThenBy(item => item.Id),
		"latest_ccu" => samples.OrderByDescending(item => item.Ccu).ThenBy(item => item.Id),
		"visits_rate" => samples.OrderByDescending(item => item.VisitsRate).ThenBy(item => item.Id),
		"last_seen" => samples.OrderByDescending(item => item.LastSeen).ThenBy(item => item.Id),
		"first_seen" => samples.OrderByDescending(item => item.FirstSeen).ThenBy(item => item.Id),
		"universe_id" => samples.OrderBy(item => item.Id),
		_ => throw new ArgumentOutOfRangeException(nameof(sort))
	}).ToArray();

	private async Task<CatalogSample[]> SeedSortSamplesAsync()
	{
		DateTime current = DateTime.UtcNow.AddMinutes(-5);
		current = new DateTime(current.Ticks / 10 * 10, DateTimeKind.Utc);
		await using var db = fixture.CreateContext();
		List<CatalogSample> samples = [];
		List<DiscoveryOrigin> origins = [];
		// Deliberately shuffled insertion order; names run opposite to Universe ID.
		// Tied primary keys cross both page boundaries, and missing metrics sort last.
		foreach (int index in Enumerable.Range(0, 63).OrderBy(value => value * 17 % 63))
		{
			long id = 908000001L + index;
			string? name = index % 3 == 2 ? null : $"[SORT FIXTURE] {63 - index:D3}";
			DateTime first = current.AddDays(-20 + index % 4);
			DateTime last = current.AddHours(-1 - index % 3);
			decimal? ccu = index >= 57 ? null : index % 7 == 0 ? 0 : (index % 6 + 1) * 100;
			decimal baseline = index == 20 ? 0 : (index * 5 % 6 + 1) * 100;
			decimal? growth = ccu.HasValue && baseline > 0 ? (ccu.Value - baseline) * 100 / baseline : null;
			decimal? rate = index >= 57 || index == 21 ? null : index * 7 % 9 * 10;
			samples.Add(new(id, name, first, last, ccu, growth, rate));
			if (index % 3 == 0)
			{
				db.Games.Add(new GameRow { UniverseId = id, Name = name!, DeveloperName = "fixture",
					FirstSeenAtUtc = current, PersistedAtUtc = current, ExpiresAtUtc = current.AddDays(2) });
			}
			foreach (DateTime fetched in new[] { first, last })
			{
				string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"sort-fixture/{id}/{fetched:O}"))).ToLowerInvariant();
				origins.Add(new(id, "roblox_charts", key, fetched, JsonSerializer.Serialize(new
				{
					Name = index % 3 == 0 ? "Discovery metadata must not overwrite the retained game name" : name,
					Genre = "Fixture"
				})));
			}
			if (ccu.HasValue)
			{
				AddObservation(db, id, "ccu", ccu.Value, current);
				AddObservation(db, id, "ccu", baseline, current.AddDays(-1));
				AddObservation(db, id, "visits", index == 21 ? 900 : 1000 + rate!.Value, current);
				AddObservation(db, id, "visits", 1000, current.AddDays(-1));
			}
		}
		await db.SaveChangesAsync();
		await new PostgresDiscoveryCatalog(db).IngestAsync(origins, current.AddDays(2), default);
		return samples.ToArray();
	}

	private static void AddObservation(TrendsDbContext db, long id, string metric, decimal value, DateTime at)
	{
		db.GameObservations.Add(new GameObservationRow
		{
			Id = Guid.NewGuid(), UniverseId = id, SourceId = "roblox", EntityKind = "game", ExternalEntityId = id.ToString(CultureInfo.InvariantCulture),
			SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"), MetricKey = metric, Value = value,
			UnitScale = metric == "ccu" ? "concurrent_players" : "count", WindowStartUtc = at, WindowEndUtc = at,
			ObservedAtUtc = at, CollectedAtUtc = at, DataQuality = "observed", Provenance = "fixture://catalog-sort", AdapterVersion = "fixture-v1",
			PersistedAtUtc = DateTime.UtcNow.AddMinutes(-1), ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
		});
	}

	private sealed record CatalogSample(long Id, string? Name, DateTime FirstSeen, DateTime LastSeen, decimal? Ccu, decimal? Growth, decimal? VisitsRate);

	private sealed class BrowseApiFactory(string connection) : WebApplicationFactory<Program>
	{
		protected override void ConfigureWebHost(IWebHostBuilder builder)
		{
			builder.UseEnvironment("Production");
			// These settings must exist before Program reads the API profile and
			// selects persistence; a deferred ConfigureAppConfiguration is too late.
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", connection);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			builder.UseSetting("Sources:YouTube:ApiKey", string.Empty);
			builder.UseSetting("GoogleDrive:AccessToken", string.Empty);
		}
	}
}
