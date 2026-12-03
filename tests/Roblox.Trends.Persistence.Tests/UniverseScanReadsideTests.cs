using System.Globalization;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class UniverseScanReadsideTests(PostgresFixture fixture)
	: IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private const string ScanSource = "roblox_universe_scan";
	private const long ZeroOnlineId = 940000001;
	private const long UnknownOnlineId = 940000002;
	private const long OtherSourceId = 940000003;

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ExcludedScanHistoryStaysVisibleWithoutClaimingTheGameIsActivelyMonitored()
	{
		DateTime now = DateTime.UtcNow.AddMinutes(-1);
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		await catalog.IngestAsync([
			new(1, ScanSource, new string('1', 64), now, "{\"Name\":\"Excluded scan\"}"),
			new(2, ScanSource, new string('2', 64), now, "{\"Name\":\"Probation\"}"),
			new(3, "roblox_search", new string('3', 64), now, "{\"Name\":\"Ordinary search\"}"),
			new(4, ScanSource, new string('4', 64), now, "{\"Name\":\"Rediscovered scan\"}"),
			new(4, "roblox_search", new string('5', 64), now, "{\"Name\":\"Rediscovered scan\"}"),
			new(5, "roblox_charts", new string('6', 64), now, "{\"Name\":\"Legacy charts\"}")
		], now.AddDays(2), default);
		await new PostgresUniverseCandidateRegistry(db, TimeProvider.System).RegisterAsync([1, 2, 4], default);
		await db.Database.ExecuteSqlRawAsync("UPDATE universe_scan_candidates SET status='excluded', reason='test' WHERE universe_id IN (1,4)");
		for (int id = 1; id <= 5; id++)
		{
			string mode = id == 5 ? "charts" : id == 2 ? "reserve" : "active";
			await db.Database.ExecuteSqlInterpolatedAsync($"""
				INSERT INTO candidate_monitor_snapshots
				    (id, universe_id, mode, reason, qualification_status, qualification_policy_version,
				    mode_since_utc, persisted_at_utc, next_due_at_utc, expires_at_utc)
				VALUES ({Guid.NewGuid()}, {id}, {mode}, 'test', 'undetermined', 'test',
				    {now}, {now}, {now.AddHours(6)}, {now.AddDays(2)})
				""");
		}
		await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO roblox_chart_tracking_snapshots
			    (id, universe_id, last_top_seen_at_utc, first_tracked_at_utc, persisted_at_utc, expires_at_utc)
			VALUES ({Guid.NewGuid()}, 5, {now}, {now}, {now}, {now.AddDays(2)})
			""");

		var browser = new PostgresDiscoveryCatalogBrowser(db, TimeProvider.System);
		DiscoveryBrowsePage all = await browser.BrowseAsync(new(SortBy: "universe_id"), default);
		Assert.Equal(5, all.Total);
		Assert.Null(all.Items[0].MonitoringMode);
		Assert.All(all.Items.Skip(1).Take(3), item => Assert.Equal("active", item.MonitoringMode));
		Assert.Equal("charts", all.Items[4].MonitoringMode);
		DiscoveryBrowsePage active = await browser.BrowseAsync(new(SortBy: "universe_id", Mode: "active"), default);
		Assert.Equal(new long[] { 2, 3, 4 }, active.Items.Select(item => item.UniverseId));
		DiscoveryBrowsePage scanActive = await browser.BrowseAsync(new(Source: ScanSource, SortBy: "universe_id", Mode: "active"), default);
		Assert.Equal(new long[] { 2, 4 }, scanActive.Items.Select(item => item.UniverseId));
		DiscoveryBrowsePage scanUnknown = await browser.BrowseAsync(new(Source: ScanSource, Mode: "unknown"), default);
		Assert.Equal(1L, Assert.Single(scanUnknown.Items).UniverseId);

		var monitored = new PostgresMonitoredGamesReader(db, TimeProvider.System);
		MonitoredGamesPage monitoredAll = await monitored.BrowseAsync(new(SortBy: "universe_id"), default);
		Assert.Equal(5, monitoredAll.Items.Count);
		Assert.Equal("unknown", monitoredAll.Items[0].MonitoringMode);
		Assert.Equal("not_eligible_for_monitoring", monitoredAll.Items[0].MonitoringModeReason);
		Assert.Null(monitoredAll.Items[0].NextDueAtUtc);
		Assert.All(monitoredAll.Items.Skip(1).Take(3), item => Assert.Equal("active", item.MonitoringMode));
		Assert.Equal("charts", monitoredAll.Items[4].MonitoringMode);
		MonitoredGamesPage monitoredActive = await monitored.BrowseAsync(new(Mode: "active", SortBy: "universe_id"), default);
		Assert.Equal(new long[] { 2, 3, 4 }, monitoredActive.Items.Select(item => item.UniverseId));
		MonitoredGamesPage monitoredScanActive = await monitored.BrowseAsync(new(Source: ScanSource, Mode: "active", SortBy: "universe_id"), default);
		Assert.Equal(new long[] { 2, 4 }, monitoredScanActive.Items.Select(item => item.UniverseId));
		MonitoredGamesPage monitoredUnknown = await monitored.BrowseAsync(new(Source: ScanSource, Mode: "unknown"), default);
		Assert.Equal(1L, Assert.Single(monitoredUnknown.Items).UniverseId);
		MonitoredGamesPage monitoredCharts = await monitored.BrowseAsync(new(Mode: "charts"), default);
		Assert.Equal(5L, Assert.Single(monitoredCharts.Items).UniverseId);
	}

	[Fact]
	public async Task ScanSourceRemainsVisibleAndFilterableWithoutTurningMissingOnlineIntoZero()
	{
		DateTime now = DateTime.UtcNow.AddMinutes(-1);
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		await catalog.IngestAsync([
			new(ZeroOnlineId, ScanSource, new string('a', 64), now, "{\"Name\":\"Zero online\"}"),
			new(ZeroOnlineId, ScanSource, new string('b', 64), now, "{\"Name\":\"Zero online\"}"),
			new(UnknownOnlineId, ScanSource, new string('c', 64), now, "{\"Name\":\"Unknown online\"}"),
			new(ZeroOnlineId, "roblox_search", new string('d', 64), now, "{\"Name\":\"Zero online\"}"),
			new(OtherSourceId, "roblox_search", new string('e', 64), now, "{\"Name\":\"Search only\"}")
		], now.AddDays(2), default);
		db.GameObservations.Add(new GameObservationRow
		{
			Id = Guid.NewGuid(), UniverseId = ZeroOnlineId, SourceId = "roblox", EntityKind = "game",
			ExternalEntityId = ZeroOnlineId.ToString(CultureInfo.InvariantCulture),
			SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
			MetricKey = "ccu", Value = 0, UnitScale = "concurrent_players",
			ObservedAtUtc = now, CollectedAtUtc = now, WindowStartUtc = now, WindowEndUtc = now,
			DataQuality = "observed", Provenance = "fixture://universe-scan-readside", AdapterVersion = "fixture-v1",
			PersistedAtUtc = now, ExpiresAtUtc = now.AddDays(2)
		});
		await db.SaveChangesAsync();

		var browser = new PostgresDiscoveryCatalogBrowser(db, TimeProvider.System);
		DiscoveryBrowsePage scan = await browser.BrowseAsync(new(Source: ScanSource, SortBy: "universe_id"), default);
		Assert.Equal(2, scan.Total);
		Assert.Equal(new[] { ZeroOnlineId, UnknownOnlineId }, scan.Items.Select(item => item.UniverseId));
		Assert.Equal(0m, scan.Items[0].LatestCcu);
		Assert.Null(scan.Items[1].LatestCcu);
		Assert.All(scan.Items, item => Assert.Equal("undetermined", item.Qualification));
		Assert.Equal(3, (await browser.BrowseAsync(new(), default)).Total);
		DiscoveryBrowsePage zeroMinimum = await browser.BrowseAsync(new(Source: ScanSource, MinCcu: 0), default);
		Assert.Equal(ZeroOnlineId, Assert.Single(zeroMinimum.Items).UniverseId);

		var monitored = new PostgresMonitoredGamesReader(db, TimeProvider.System);
		MonitoredGamesPage scanGames = await monitored.BrowseAsync(new(Source: ScanSource, SortBy: "universe_id"), default);
		Assert.Equal(2, scanGames.Items.Count);
		Assert.Equal(0m, scanGames.Items[0].Ccu.Value);
		Assert.Null(scanGames.Items[1].Ccu.Value);
		Assert.All(scanGames.Items, item => Assert.Equal(new[] { ScanSource }, item.DiscoverySources));
		MonitoredGamesPage allGames = await monitored.BrowseAsync(new(SortBy: "universe_id"), default);
		Assert.Equal(3, allGames.Items.Count);
		Assert.Equal(new[] { "roblox_search", ScanSource }, allGames.Items[0].DiscoverySources);

		var diagnostics = new PostgresMonitoringDiagnosticsReader(db, TimeProvider.System, MonitoringExpectedWorkersPolicy.Empty);
		MonitoringCatalogCoverage coverage = await diagnostics.ReadCoverageAsync(ScanSource, default);
		Assert.Equal(2, coverage.RetainedUniverseIds);
		Assert.Equal(1, coverage.MultiOriginUniverseIds);
		Assert.Equal(1, coverage.WithAnyObservation);
		Assert.Equal(1, coverage.WithoutRetainedObservation);
		Assert.Equal(1, coverage.Ccu.Fresh);
		Assert.Equal(2, coverage.UnknownOrStaleQualification);
		Assert.Equal(3, (await diagnostics.ReadCoverageAsync("all", default)).RetainedUniverseIds);

		await using var factory = new ScanApiFactory(fixture.ConnectionString);
		using HttpClient client = factory.CreateClient();
		DiscoveryBrowsePage apiBrowse = Assert.IsType<DiscoveryBrowsePage>(await client.GetFromJsonAsync<DiscoveryBrowsePage>(
			$"/api/v1/roblox/discovery/candidates/search?source={ScanSource}&sortBy=universe_id"));
		Assert.Equal(2, apiBrowse.Total);
		MonitoredGamesPage apiGames = Assert.IsType<MonitoredGamesPage>(await client.GetFromJsonAsync<MonitoredGamesPage>(
			$"/api/v1/monitoring/games?source={ScanSource}&sortBy=universe_id"));
		Assert.Equal(new[] { ZeroOnlineId, UnknownOnlineId }, apiGames.Items.Select(item => item.UniverseId));
		MonitoringCatalogCoverage apiCoverage = Assert.IsType<MonitoringCatalogCoverage>(await client.GetFromJsonAsync<MonitoringCatalogCoverage>(
			$"/api/v1/monitoring/catalog/coverage?source={ScanSource}"));
		Assert.Equal(2, apiCoverage.RetainedUniverseIds);
		Assert.Equal(1, apiCoverage.WithoutRetainedObservation);
	}

	private sealed class ScanApiFactory(string connection) : WebApplicationFactory<Program>
	{
		protected override void ConfigureWebHost(IWebHostBuilder builder)
		{
			builder.UseEnvironment("Production");
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", connection);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			builder.UseSetting("Sources:YouTube:ApiKey", string.Empty);
			builder.UseSetting("GoogleDrive:AccessToken", string.Empty);
		}
	}
}
