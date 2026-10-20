using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Search JSON is a request description, not an authorization to send an HTTP request.</summary>
public sealed record SearchDiscoveryPayload(string Query, string QueryKey, string GeneratorVersion,
    string SessionId, string? PageToken, int PageIndex, int MaximumPages);

/// <summary>Each recommendation page identifies one Universe (never a Place ID).</summary>
public sealed record RecommendationDiscoveryPayload(long UniverseId, string? PaginationKey,
    int PageIndex, int MaximumPages, int MaximumDepth);

public sealed record RecommendationDiscoveryPath(long RootUniverseId, long[] Trail);

public sealed record DiscoveryStageResult(string Status, int Candidates, int Created,
    int AdditionalPaths, int Duplicates, int Rejected);

/// <summary>Fresh, retained game IDs for bounded graph seed selection, independent of names.</summary>
public interface IDiscoveryRecommendationSeedSource
{
    Task<IReadOnlyList<long>> ReadRecentUniverseIdsAsync(int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Explicit staging only. Nothing here registers a worker, makes HTTP requests, or periodically
/// expands the graph. Start a plan only after verifying provider access and acceptable usage.
/// </summary>
public sealed class DiscoverySourcePlanner(IDiscoveryWorkQueue queue,
    DiscoveryQueryGenerator queryGenerator, IDiscoveryRecommendationSeedSource recommendationSeeds)
{
    public const string SearchVersion = "roblox-search-candidate-v1";
    public const string RecommendationsVersion = "roblox-recommendations-candidate-v1";

    public async Task<DiscoveryStageResult> StageSearchAsync(string runKey, int maximumQueries,
        int maximumWork, int maximumPagesPerQuery, DateTime expiresAtUtc, CancellationToken cancellationToken)
    {
        Validate(runKey, maximumWork, expiresAtUtc);
        if (maximumQueries is < 1 or > 100 || maximumPagesPerQuery is < 1 or > 5)
            throw new ArgumentOutOfRangeException(nameof(maximumQueries));
        DiscoveryQueryGeneration generation = await queryGenerator.GenerateAsync(maximumQueries, cancellationToken);
        if (generation.Queries.Count == 0)
            return new DiscoveryStageResult(generation.Status, 0, 0, 0, 0, 0);

        var plan = new DiscoveryWorkPlan(MakePlanKey("search", runKey), "roblox_search",
            SearchVersion, expiresAtUtc, maximumWork);
        string sessionId = DeterministicGuid(plan.PlanKey).ToString("D");
        int created = 0, paths = 0, duplicates = 0, rejected = 0;
        foreach (GeneratedDiscoveryQuery term in generation.Queries)
        {
            var payload = new SearchDiscoveryPayload(term.Query, term.Key, term.GeneratorVersion,
                sessionId, null, 0, maximumPagesPerQuery);
            var work = SearchWork(plan, payload, JsonSerializer.Serialize(new
            {
                term.Method, term.Language, term.Lineage, term.AdditionalOriginsOmitted
            }));
            DiscoveryEnqueueStatus status = (await queue.EnqueueAsync(work, cancellationToken)).Status;
            Count(status, ref created, ref paths, ref duplicates, ref rejected);
        }
        return new DiscoveryStageResult("staged_not_active_" + generation.Status, generation.Queries.Count, created, paths, duplicates, rejected);
    }

    public async Task<DiscoveryStageResult> StageRecommendationsAsync(string runKey, int maximumSeeds,
        int maximumWork, int maximumDepth, int maximumPagesPerNode, DateTime expiresAtUtc,
        CancellationToken cancellationToken)
    {
        Validate(runKey, maximumWork, expiresAtUtc);
        if (maximumSeeds is < 1 or > 100 || maximumDepth is < 0 or > 3
            || maximumPagesPerNode is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(maximumSeeds));
        var games = await recommendationSeeds.ReadRecentUniverseIdsAsync(maximumSeeds, cancellationToken);
        var plan = new DiscoveryWorkPlan(MakePlanKey("recommendations", runKey), "roblox_recommendations",
            RecommendationsVersion, expiresAtUtc, maximumWork);
        int created = 0, paths = 0, duplicates = 0, rejected = 0;
        foreach (long universeId in games)
        {
            var payload = new RecommendationDiscoveryPayload(universeId, null,
                0, maximumPagesPerNode, maximumDepth);
            var path = new RecommendationDiscoveryPath(universeId, [universeId]);
            DiscoveryEnqueueStatus status = (await queue.EnqueueAsync(RecommendationWork(plan, payload,
                path, 0), cancellationToken)).Status;
            Count(status, ref created, ref paths, ref duplicates, ref rejected);
        }
        return new DiscoveryStageResult(games.Count == 0 ? "no_retained_candidates" : "staged_not_active",
            games.Count, created, paths, duplicates, rejected);
    }

    public static DiscoveryWorkRequest SearchWork(DiscoveryWorkPlan plan,
        SearchDiscoveryPayload payload, string pathJson)
    {
        if (plan.SourceId != "roblox_search" || payload.Query.Length is < 1 or > 128
            || payload.QueryKey.Length != 64 || payload.SessionId.Length is < 1 or > 64
            || payload.GeneratorVersion.Length is < 1 or > 128
            || payload.PageIndex is < 0 or > 4 || payload.MaximumPages is < 1 or > 5
            || payload.PageIndex >= payload.MaximumPages)
            throw new ArgumentException("Invalid Search source work.");
        ValidateCursor(payload.PageToken);
        string key = "search:" + Hash($"{payload.QueryKey}\n{payload.PageToken ?? ""}");
        return new DiscoveryWorkRequest(plan, key, "roblox-search", JsonSerializer.Serialize(payload),
            pathJson, payload.PageIndex, null);
    }

    public static DiscoveryWorkRequest RecommendationWork(DiscoveryWorkPlan plan,
        RecommendationDiscoveryPayload payload, RecommendationDiscoveryPath path, int depth)
    {
        if (plan.SourceId != "roblox_recommendations" || payload.UniverseId <= 0
            || payload.PageIndex is < 0 or > 2 || payload.MaximumPages is < 1 or > 3
            || payload.PageIndex >= payload.MaximumPages || payload.MaximumDepth is < 0 or > 3
            || depth is < 0 or > 3 || path.RootUniverseId <= 0
            || path.Trail.Length == 0 || path.Trail.Length > 4
            || path.Trail[^1] != payload.UniverseId || path.Trail[0] != path.RootUniverseId
            || path.Trail.Distinct().Count() != path.Trail.Length || depth != path.Trail.Length - 1)
            throw new ArgumentException("Invalid recommendation path or work.");
        ValidateCursor(payload.PaginationKey);
        // Depth and seed are path properties; the same node/page is fetched once per plan.
        string key = "recommendation:" + Hash($"{payload.UniverseId}\n{payload.PaginationKey ?? ""}");
        return new DiscoveryWorkRequest(plan, key, "roblox-recommendations", JsonSerializer.Serialize(payload),
            JsonSerializer.Serialize(path), depth, path.RootUniverseId);
    }

    public static void ValidateCursor(string? cursor)
    {
        if (cursor is null) return;
        if (cursor.Length is < 1 or > 1024 || cursor.Any(char.IsControl))
            throw new ArgumentException("Invalid opaque provider continuation cursor.");
    }

    private static void Validate(string runKey, int maximumWork, DateTime expiresAtUtc)
    {
        if (string.IsNullOrWhiteSpace(runKey) || runKey.Length > 64
            || maximumWork is < 1 or > 10000 || expiresAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Invalid bounded discovery staging parameters.");
    }

    private static string MakePlanKey(string source, string runKey) =>
        $"{source}-v1-" + Hash(runKey)[..24];

    private static string Hash(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    private static Guid DeterministicGuid(string value) => new(Convert.FromHexString(Hash(value)[..32]));

    private static void Count(DiscoveryEnqueueStatus status,
        ref int created, ref int paths, ref int duplicates, ref int rejected)
    {
        if (status == DiscoveryEnqueueStatus.Created) created++;
        else if (status == DiscoveryEnqueueStatus.PathAdded) paths++;
        else if (status == DiscoveryEnqueueStatus.Duplicate) duplicates++;
        else rejected++;
    }
}
