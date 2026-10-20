using System.Security.Cryptography;
using System.Text;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

/// <summary>Disposable PostgreSQL integration test; intentionally requires no Roblox network access.</summary>
public sealed class DiscoverySourceFixturePipelineTests(PostgresFixture fixture)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CatalogToGeneratedSearchToRecommendationsPersistsWithoutDuplicateGames()
    {
        await using var db = fixture.CreateContext();
        var catalog = new PostgresDiscoveryCatalog(db);
        var queue = new PostgresDiscoveryWorkQueue(db, new PostgresJobQueue(db), catalog);
        var planner = new DiscoverySourcePlanner(queue,
            new DiscoveryQueryGenerator(new PostgresDiscoveryQuerySeedSource(db)),
            new PostgresDiscoveryRecommendationSeedSource(db));
        var executor = new RobloxDiscoveryFixtureExecutor(queue, new RobloxDiscoveryPageAdapter());
        var now = DateTime.UtcNow;
        string originalKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("chart-1111")))
            .ToLowerInvariant();
        Assert.Equal(1, await catalog.IngestAsync(
            [new DiscoveryOrigin(1111, "roblox_charts", originalKey, now.AddSeconds(-1),
                "{\"Name\":\"Haunted Circus\",\"Genre\":\"Adventure\"}")], now.AddDays(1), default));

        var stagedSearch = await planner.StageSearchAsync("fixture-search-2026", 1, 20, 2,
            now.AddDays(1), default);
        Assert.Equal(1, stagedSearch.Created);
        var searchLease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(
            "roblox_search", "fixture-worker", TimeSpan.FromMinutes(2), default));
        Assert.True((await executor.CompleteFixtureAsync(searchLease,
            "{\"searchResults\":[{\"contentGroupType\":\"Game\",\"contents\":[{\"universeId\":2222,\"placeId\":9999,\"name\":\"Fresh Circus\"}]}]}",
            now, default)).Owned);
        var candidates = await catalog.ListCandidatesAsync(10, null, default);
        Assert.Equal(new long[] { 1111, 2222 }, candidates.Select(x => x.UniverseId).ToArray());

        var stagedGraph = await planner.StageRecommendationsAsync("fixture-rec-2026", 2,
            20, 0, 1, now.AddDays(1), default);
        Assert.Equal(2, stagedGraph.Created);
        var graphLease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(
            "roblox_recommendations", "fixture-worker", TimeSpan.FromMinutes(2), default));
        // The newest retained discovery is prioritized, not the smallest Universe ID.
        Assert.Equal(2222L, graphLease.Work.SeedUniverseId);
        Assert.True((await executor.CompleteFixtureAsync(graphLease,
            "{\"games\":[{\"universeId\":3333,\"name\":\"Beyond Charts\"}]}", now, default)).Owned);
        candidates = await catalog.ListCandidatesAsync(10, null, default);
        Assert.Equal(new long[] { 1111, 2222, 3333 }, candidates.Select(x => x.UniverseId).ToArray());
        var origins = await catalog.GetOriginsAsync(3333, 10, default);
        Assert.Single(origins);
        Assert.Equal("roblox_recommendations", origins[0].SourceId);
        Assert.NotNull(origins[0].SeedUniverseId);
        Assert.Contains("ProviderUniverseId", origins[0].EvidenceJson);
    }
}
