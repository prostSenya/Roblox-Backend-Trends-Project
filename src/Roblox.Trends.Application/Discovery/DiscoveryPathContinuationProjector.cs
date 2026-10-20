using System.Text.Json;

namespace Roblox.Trends.Application.Discovery;

/// <summary>
/// Reprojects a saved page for a newly discovered ancestor path without issuing another HTTP request.
/// Recommendation children are selected separately for each path: a cycle for root A might not
/// be a cycle for root B. Paging always belongs to the current node, not to its root seed.
/// </summary>
public static class DiscoveryPathContinuationProjector
{
    private const int MaximumChildrenPerRecommendationPage = 8;
    private const int MaximumTask58GraphChildren = 2;

    private static int GetChildLimit(DiscoveryWorkRequest parent) =>
        parent.Plan.PlanVersion == DiscoverySourcePlanner.RecommendationsGraphVersion
            ? MaximumTask58GraphChildren : MaximumChildrenPerRecommendationPage;

    /// <summary>Reports when path-dependent branching discarded eligible graph edges.</summary>
    public static bool HitsBranchLimit(DiscoveryWorkRequest parent, IReadOnlyList<DiscoveryOrigin> origins,
        string pathJson, int pathDepth)
    {
        if (parent.Plan.SourceId != "roblox_recommendations") return false;
        RecommendationDiscoveryPayload? payload;
        try { payload = JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(parent.RequestJson); }
        catch (JsonException) { return false; }
        if (payload is null || payload.UniverseId <= 0 || pathDepth >= payload.MaximumDepth)
            return false;
        var path = JsonSerializer.Deserialize<RecommendationDiscoveryPath>(pathJson);
        if (path is null || path.Trail is null) return false;
        var ids = new HashSet<long>();
        foreach (DiscoveryOrigin result in origins)
        {
            if (result.UniverseId == payload.UniverseId || path.Trail.Contains(result.UniverseId)) continue;
            ids.Add(result.UniverseId);
            if (ids.Count > GetChildLimit(parent)) return true;
        }
        return false;
    }

    public static IReadOnlyList<DiscoveryWorkRequest> Project(
        DiscoveryWorkRequest parent, IReadOnlyList<DiscoveryOrigin> origins,
        IReadOnlyList<DiscoveryWorkRequest> continuations, string pathJson,
        long? seedUniverseId, int pathDepth)
    {
        if (parent.Plan.SourceId == "roblox_search")
        {
            var output = new List<DiscoveryWorkRequest>(continuations.Count);
            foreach (DiscoveryWorkRequest item in continuations)
            {
                var payload = JsonSerializer.Deserialize<SearchDiscoveryPayload>(item.RequestJson)
                    ?? throw new ArgumentException("Invalid retained search continuation.");
                output.Add(DiscoverySourcePlanner.SearchWork(parent.Plan, payload, pathJson));
            }
            return output;
        }
        if (parent.Plan.SourceId == "roblox_developer")
        {
            if (continuations.Count != 0)
                throw new ArgumentException("Creator Discovery never follows pagination or graph edges.");
            return [];
        }
        if (parent.Plan.SourceId != "roblox_recommendations")
            throw new ArgumentException("Unsupported discovery source.", nameof(parent));

        // Older synthetic Task 29 fixtures exercise the generic queue with opaque request JSON.
        // They do not have a recommendation payload; real RecommendationWork is always typed.
        RecommendationDiscoveryPayload? request;
        try { request = JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(parent.RequestJson); }
        catch (JsonException) { request = null; }
        if (request is null || request.UniverseId <= 0 || request.MaximumPages <= 0)
            return continuations.Select(item => item with
            {
                PathJson = pathJson, SeedUniverseId = seedUniverseId
            }).ToArray();

        var path = JsonSerializer.Deserialize<RecommendationDiscoveryPath>(pathJson)
            ?? throw new ArgumentException("Missing recommendation path.");
        if (path.RootUniverseId != seedUniverseId || path.Trail.Length == 0
            || path.Trail[^1] != request.UniverseId || path.Trail.Length - 1 != pathDepth
            || path.Trail.Distinct().Count() != path.Trail.Length)
            throw new ArgumentException("Stored recommendation ancestry is inconsistent.");

        int childLimit = GetChildLimit(parent);
        var projected = new List<DiscoveryWorkRequest>(childLimit + 1);
        if (pathDepth < request.MaximumDepth)
        {
            var selected = new HashSet<long>();
            foreach (DiscoveryOrigin game in origins)
            {
                if (game.UniverseId == request.UniverseId || path.Trail.Contains(game.UniverseId)
                    || !selected.Add(game.UniverseId)) continue;
                if (selected.Count > childLimit) break;
                var child = new RecommendationDiscoveryPayload(game.UniverseId, null, 0,
                    request.MaximumPages, request.MaximumDepth);
                var childPath = new RecommendationDiscoveryPath(path.RootUniverseId,
                    [.. path.Trail, game.UniverseId]);
                projected.Add(DiscoverySourcePlanner.RecommendationWork(parent.Plan, child,
                    childPath, pathDepth + 1));
            }
        }

        foreach (DiscoveryWorkRequest template in continuations)
        {
            RecommendationDiscoveryPayload? next = JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(template.RequestJson);
            if (next is null) throw new ArgumentException("Invalid retained recommendation continuation.");
            // Child edges are generated from retained origins, not from the original path's
            // already filtered continuation list. Only same-node pagination is a template.
            if (next.UniverseId != request.UniverseId) continue;
            if (next.PageIndex != request.PageIndex + 1 || next.PaginationKey is null)
                throw new ArgumentException("Invalid retained recommendation page cursor.");
            projected.Add(DiscoverySourcePlanner.RecommendationWork(parent.Plan, next, path, pathDepth));
        }
        return projected;
    }
}
