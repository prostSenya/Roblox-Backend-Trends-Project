using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class SchedulerControlAndCatalogBrowseTests(PostgresFixture fixture)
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
}
