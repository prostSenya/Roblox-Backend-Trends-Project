using System.Text.Json;
using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class DiscoveryPathContinuationProjectorTests
{
    [Fact]
    public void OtherAncestorCanTraverseAnEdgeThatWasCyclicForTheOriginalRoot()
    {
        var plan = Plan();
        var request = Node(plan, 200, 100, 100, 200);
        DiscoveryOrigin[] results = [Origin(100), Origin(400)];
        var first = DiscoveryPathContinuationProjector.Project(request, results, [],
            request.PathJson, request.SeedUniverseId, request.Depth);
        Assert.Single(first);
        Assert.Equal(400L, Target(Assert.Single(first)));

        var alternate = new RecommendationDiscoveryPath(300, [300, 200]);
        var second = DiscoveryPathContinuationProjector.Project(request, results, [],
            JsonSerializer.Serialize(alternate), 300, 1);
        Assert.Equal(new long[] { 100, 400 }, second.Select(Target).ToArray());
        Assert.All(second, item => Assert.Equal(300L, item.SeedUniverseId));
    }

    [Fact]
    public void ShorterLatePathRecoversChildrenEvenIfOriginalPathReachedDepthLimit()
    {
        var plan = Plan();
        var leaf = Node(plan, 200, 100, 100, 111, 122, 200);
        var atLimit = DiscoveryPathContinuationProjector.Project(leaf, [Origin(400)], [],
            leaf.PathJson, leaf.SeedUniverseId, leaf.Depth);
        Assert.Empty(atLimit);
        var shorter = JsonSerializer.Serialize(new RecommendationDiscoveryPath(300, [300, 200]));
        var projected = DiscoveryPathContinuationProjector.Project(leaf, [Origin(400)], [], shorter, 300, 1);
        Assert.Equal(400L, Target(Assert.Single(projected)));
        Assert.Equal(2, projected[0].Depth);
    }

    [Fact]
    public void ANewAncestorRebasesPaginationWithoutChangingItsNetworkIdentity()
    {
        var plan = Plan();
        var parent = Node(plan, 200, 100, 100, 200);
        var nextPayload = new RecommendationDiscoveryPayload(200, "opaque", 1, 2, 3);
        var template = DiscoverySourcePlanner.RecommendationWork(plan, nextPayload,
            new RecommendationDiscoveryPath(100, [100, 200]), 1);
        var newPath = new RecommendationDiscoveryPath(300, [300, 200]);
        var projected = DiscoveryPathContinuationProjector.Project(parent, [], [template],
            JsonSerializer.Serialize(newPath), 300, 1);
        var next = Assert.Single(projected);
        Assert.Equal(template.WorkKey, next.WorkKey);
        Assert.Equal(template.RequestJson, next.RequestJson);
        Assert.Equal(300L, next.SeedUniverseId);
    }

    private static DiscoveryWorkPlan Plan() => new("graph-projection-test", "roblox_recommendations", "v1",
        DateTime.UtcNow.AddDays(1), 100);

    private static DiscoveryWorkRequest Node(DiscoveryWorkPlan plan, long id, long root, params long[] trail) =>
        DiscoverySourcePlanner.RecommendationWork(plan,
            new RecommendationDiscoveryPayload(id, null, 0, 2, 3),
            new RecommendationDiscoveryPath(root, trail), trail.Length - 1);

    private static DiscoveryOrigin Origin(long id) =>
        new(id, "roblox_recommendations", new string('a', 64), DateTime.UtcNow, "{}");

    private static long Target(DiscoveryWorkRequest request) =>
        JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(request.RequestJson)!.UniverseId;
}
