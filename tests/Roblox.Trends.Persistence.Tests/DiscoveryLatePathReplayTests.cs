using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

/// <summary>Database-only replay of a graph's late second ancestor (no Roblox HTTP).</summary>
public sealed class DiscoveryLatePathReplayTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ASecondSeedAfterCompletedPagesReachesGrandchildrenWithoutRefetch()
    {
        var plan = new DiscoveryWorkPlan("late-path-" + Guid.NewGuid().ToString("N"),
            "roblox_recommendations", DiscoverySourcePlanner.RecommendationsVersion,
            DateTime.UtcNow.AddDays(1), 50, 8);
        DiscoveryWorkRequest Node(long id, long root, params long[] trail) =>
            DiscoverySourcePlanner.RecommendationWork(plan,
                new RecommendationDiscoveryPayload(id, null, 0, 1, 3),
                new RecommendationDiscoveryPath(root, trail), trail.Length - 1);

        await using (var db = fixture.CreateContext())
        {
            var queue = Queue(db);
            Assert.Equal(DiscoveryEnqueueStatus.Created,
                (await queue.EnqueueAsync(Node(200, 100, 100, 200), default)).Status);
            var adapter = new RobloxDiscoveryFixtureExecutor(queue, new RobloxDiscoveryPageAdapter());
            var lease200 = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "first", TimeSpan.FromMinutes(2), default));
            Assert.Equal(200L, JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(lease200.Work.RequestJson)!.UniverseId);
            Assert.True((await adapter.CompleteFixtureAsync(lease200,
                "{\"games\":[{\"universeId\":100},{\"universeId\":400}]}", DateTime.UtcNow, default)).Owned);
            // 100 is an ancestor on the first path; it must not be enqueued yet.
            var lease400 = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "first", TimeSpan.FromMinutes(2), default));
            Assert.Equal(400L, JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(lease400.Work.RequestJson)!.UniverseId);
            Assert.True((await adapter.CompleteFixtureAsync(lease400,
                "{\"games\":[{\"universeId\":500}]}", DateTime.UtcNow, default)).Owned);
            Assert.Equal(DiscoveryEnqueueStatus.PathAdded,
                (await queue.EnqueueAsync(Node(200, 300, 300, 200), default)).Status);
            Assert.Equal(2, (await new PostgresDiscoveryCatalog(db).GetOriginsAsync(400, 10, default)).Count);
            Assert.Equal(1L, (await queue.ReadPlanStatusAsync(plan.PlanKey, default))!.PendingPathReplays);
        }
        // Crash/restart boundary: only DB state survives, and no original page is requested again.
        await using (var restarted = fixture.CreateContext())
        {
            var queue = Queue(restarted);
            Assert.Equal(1, await queue.ProcessPendingPathReplaysAsync(1, default));
            // Catch-up for completed node 400 was persisted, but not processed recursively.
            Assert.Equal(1, await queue.ProcessPendingPathReplaysAsync(1, default));
            Assert.Equal(0, await queue.ProcessPendingPathReplaysAsync(10, default));
            Assert.Equal(0L, (await queue.ReadPlanStatusAsync(plan.PlanKey, default))!.PendingPathReplays);
            var root300 = await new PostgresDiscoveryCatalog(restarted).GetOriginsAsync(500, 10, default);
            Assert.Equal(2, root300.Count);
            Assert.Equal(new long[] { 100, 300 }, root300.Select(x => x.SeedUniverseId!.Value).OrderBy(x => x).ToArray());
            var node100 = Node(100, 300, 300, 200, 100);
            Assert.Equal(DiscoveryEnqueueStatus.Duplicate,
                (await queue.EnqueueAsync(node100, default)).Status);
            var node500 = Node(500, 300, 300, 200, 400, 500);
            Assert.Equal(DiscoveryEnqueueStatus.Duplicate,
                (await queue.EnqueueAsync(node500, default)).Status);
            // No duplicate completed jobs were scheduled for already fetched pages.
            Assert.Equal(2L, await restarted.Database.SqlQueryRaw<long>(
                "SELECT COUNT(*) AS \"Value\" FROM jobs WHERE job_type = 'discovery_recommendations' AND status='completed'")
                .SingleAsync());
        }
    }

    private static PostgresDiscoveryWorkQueue Queue(TrendsDbContext db) =>
        new(db, new PostgresJobQueue(db), new PostgresDiscoveryCatalog(db));
}
