using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// Strict, offline provider-contract candidates. The two JSON shapes below are supported by
/// public example clients, NOT yet accepted against a live Roblox response. No HTTP is sent.
/// Unexpected identity or schema is an error, never an empty successful page.
/// </summary>
public sealed class RobloxDiscoveryPageAdapter
{
    private const int MaximumBytes = 2_000_000;
    private const int MaximumResults = 100;
    private const int MaximumNextNodes = 8;

    public DiscoveryPageResult Parse(DiscoveryWorkRequest work, string json, DateTime fetchedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(json);
        if (fetchedAtUtc.Kind != DateTimeKind.Utc || Encoding.UTF8.GetByteCount(json) > MaximumBytes)
            throw new DiscoverySourceContractException("Invalid UTC timestamp or oversized provider page.");
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new DiscoverySourceContractException("Provider response must be an object.");
        return work.Plan.SourceId switch
        {
            "roblox_search" => ParseSearch(work, document.RootElement, fetchedAtUtc),
            "roblox_recommendations" => ParseRecommendations(work, document.RootElement, fetchedAtUtc),
            _ => throw new DiscoverySourceContractException("Unknown discovery source.")
        };
    }

    /// <summary>URL preview only. This method does NOT authorize calling the endpoint.</summary>
    public Uri BuildRequestUri(DiscoveryWorkRequest work)
    {
        if (work.Plan.SourceId == "roblox_search")
        {
            var payload = Read<SearchDiscoveryPayload>(work.RequestJson);
            DiscoverySourcePlanner.ValidateCursor(payload.PageToken);
            string url = "https://apis.roblox.com/search-api/omni-search?searchQuery="
                + Uri.EscapeDataString(payload.Query) + "&sessionId=" + Uri.EscapeDataString(payload.SessionId)
                + "&pageType=all";
            if (payload.PageToken is not null)
                url += "&pageToken=" + Uri.EscapeDataString(payload.PageToken);
            return new Uri(url);
        }
        if (work.Plan.SourceId == "roblox_recommendations")
        {
            var payload = Read<RecommendationDiscoveryPayload>(work.RequestJson);
            if (payload.UniverseId <= 0) throw new DiscoverySourceContractException("Invalid Universe ID.");
            DiscoverySourcePlanner.ValidateCursor(payload.PaginationKey);
            string url = "https://games.roblox.com/v1/games/recommendations/game/"
                + payload.UniverseId.ToString(CultureInfo.InvariantCulture);
            if (payload.PaginationKey is not null)
                url += "?paginationKey=" + Uri.EscapeDataString(payload.PaginationKey);
            return new Uri(url);
        }
        throw new DiscoverySourceContractException("Unknown discovery source.");
    }

    private static DiscoveryPageResult ParseSearch(DiscoveryWorkRequest work, JsonElement root, DateTime now)
    {
        var request = Read<SearchDiscoveryPayload>(work.RequestJson);
        if (request.PageIndex != work.Depth || request.MaximumPages is < 1 or > 5
            || string.IsNullOrWhiteSpace(request.Query))
            throw new DiscoverySourceContractException("Search work context mismatch.");
        if (!root.TryGetProperty("searchResults", out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
            throw new DiscoverySourceContractException("Missing searchResults array.");

        var origins = new List<DiscoveryOrigin>();
        bool truncated = false;
        int position = 1;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Object || !group.TryGetProperty("contentGroupType", out JsonElement type)
                || type.ValueKind != JsonValueKind.String)
                throw new DiscoverySourceContractException("Search group has no contentGroupType.");
            string? groupType = type.GetString();
            if (groupType is not ("Game" or "Games")) continue; // User/Group results are not game IDs.
            if (!group.TryGetProperty("contents", out JsonElement content) || content.ValueKind != JsonValueKind.Array)
                throw new DiscoverySourceContractException("Game group has no contents array.");
            foreach (JsonElement game in content.EnumerateArray())
            {
                if (origins.Count == MaximumResults) { truncated = true; break; }
                long universeId = ReadUniverseId(game);
                origins.Add(CreateOrigin(work, universeId, now, request.Query, null,
                    request.GeneratorVersion, request.PageIndex, position++, game));
            }
            if (truncated) break;
        }
        string? token = OptionalCursor(root, "nextPageToken");
        if (token is not null && token == request.PageToken)
            return new DiscoveryPageResult(origins, [], "partial", "repeated_search_cursor");
        if (truncated)
            return new DiscoveryPageResult(origins, [], "partial", "search_page_result_bound");
        if (token is null) return new DiscoveryPageResult(origins, [], "complete");
        if (request.PageIndex + 1 >= request.MaximumPages)
            return new DiscoveryPageResult(origins, [], "partial", "search_page_depth_bound");
        var next = request with { PageToken = token, PageIndex = request.PageIndex + 1 };
        return new DiscoveryPageResult(origins,
            [DiscoverySourcePlanner.SearchWork(work.Plan, next, work.PathJson)], "complete");
    }

    private static DiscoveryPageResult ParseRecommendations(DiscoveryWorkRequest work, JsonElement root, DateTime now)
    {
        var request = Read<RecommendationDiscoveryPayload>(work.RequestJson);
        var path = Read<RecommendationDiscoveryPath>(work.PathJson);
        if (request.UniverseId <= 0 || request.UniverseId != path.Trail[^1]
            || work.Depth != path.Trail.Length - 1 || request.PageIndex >= request.MaximumPages)
            throw new DiscoverySourceContractException("Recommendation work context mismatch.");
        if (!root.TryGetProperty("games", out JsonElement games) || games.ValueKind != JsonValueKind.Array)
            throw new DiscoverySourceContractException("Missing recommendations games array.");
        var origins = new List<DiscoveryOrigin>();
        var next = new List<DiscoveryWorkRequest>();
        bool resultBound = false, frontierBound = false, depthBound = false;
        var scheduled = new HashSet<long>();
        int position = 1;
        foreach (JsonElement game in games.EnumerateArray())
        {
            if (origins.Count == MaximumResults) { resultBound = true; break; }
            long universeId = ReadUniverseId(game);
            if (universeId == request.UniverseId) continue; // self-link is not a discovery
            origins.Add(CreateOrigin(work, universeId, now, null, request.UniverseId,
                DiscoverySourcePlanner.RecommendationsVersion, request.PageIndex, position++, game));
            if (path.Trail.Contains(universeId)) continue;
            if (work.Depth >= request.MaximumDepth) { depthBound = true; continue; }
            if (!scheduled.Add(universeId)) continue;
            if (next.Count == MaximumNextNodes) { frontierBound = true; continue; }
            var child = new RecommendationDiscoveryPayload(universeId, null, 0,
                request.MaximumPages, request.MaximumDepth);
            var childPath = new RecommendationDiscoveryPath(path.RootUniverseId, [.. path.Trail, universeId]);
            next.Add(DiscoverySourcePlanner.RecommendationWork(work.Plan, child, childPath, work.Depth + 1));
        }
        string? cursor = OptionalCursor(root, "nextPaginationKey");
        if (cursor is not null && cursor == request.PaginationKey)
            return new DiscoveryPageResult(origins, next, "partial", "repeated_recommendation_cursor");
        if (cursor is not null)
        {
            if (request.PageIndex + 1 >= request.MaximumPages) frontierBound = true;
            else
            {
                var continuation = request with { PaginationKey = cursor, PageIndex = request.PageIndex + 1 };
                next.Add(DiscoverySourcePlanner.RecommendationWork(work.Plan, continuation, path, work.Depth));
            }
        }
        return resultBound || frontierBound || depthBound
            ? new DiscoveryPageResult(origins, next, "partial",
                resultBound ? "recommendation_result_bound" : frontierBound ? "recommendation_frontier_bound" : "recommendation_depth_bound")
            : new DiscoveryPageResult(origins, next, "complete");
    }

    private static DiscoveryOrigin CreateOrigin(DiscoveryWorkRequest work, long universeId, DateTime now,
        string? query, long? seed, string generator, int page, int position, JsonElement game)
    {
        string? name = ReadOptionalText(game, "name", 200);
        string? genre = ReadOptionalText(game, "genre", 100);
        long? placeId = OptionalPositiveId(game, "placeId");
        string evidence = JsonSerializer.Serialize(new
        {
            Name = name, Genre = genre, ProviderUniverseId = universeId,
            ProviderPlaceId = placeId, Page = page, Position = position
        });
        string hash = Hash($"{work.Plan.PlanKey}\n{work.WorkKey}\n{page}\n{position}\n{universeId}");
        return new DiscoveryOrigin(universeId, work.Plan.SourceId, hash, now, evidence,
            QueryText: query, GeneratorVersion: generator, SeedUniverseId: seed,
            Depth: work.Depth, Position: position, RequestedContextJson: work.RequestJson);
    }

    private static long ReadUniverseId(JsonElement game)
    {
        long? id = OptionalPositiveId(game, "universeId");
        if (id is null) throw new DiscoverySourceContractException("Game has no explicit positive universeId.");
        return id.Value;
    }

    private static long? OptionalPositiveId(JsonElement game, string property)
    {
        if (game.ValueKind != JsonValueKind.Object)
            throw new DiscoverySourceContractException("Game entry is not an object.");
        if (!game.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out long id) || id <= 0)
            throw new DiscoverySourceContractException($"Invalid {property}: unsupported identity format.");
        return id;
    }

    private static string? ReadOptionalText(JsonElement game, string property, int max)
    {
        if (!game.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String || value.GetString()?.Length > max)
            throw new DiscoverySourceContractException($"Invalid {property} value.");
        return value.GetString();
    }

    private static string? OptionalCursor(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new DiscoverySourceContractException("Invalid provider continuation type.");
        string? token = value.GetString();
        if (string.IsNullOrEmpty(token)) return null;
        DiscoverySourcePlanner.ValidateCursor(token);
        return token;
    }

    private static T Read<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json)
            ?? throw new DiscoverySourceContractException("Missing request context."); }
        catch (JsonException error) { throw new DiscoverySourceContractException("Invalid request context JSON.", error); }
    }

    private static string Hash(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
}

public sealed class DiscoverySourceContractException : Exception
{
    public DiscoverySourceContractException(string message) : base(message) { }
    public DiscoverySourceContractException(string message, Exception inner) : base(message, inner) { }
}
