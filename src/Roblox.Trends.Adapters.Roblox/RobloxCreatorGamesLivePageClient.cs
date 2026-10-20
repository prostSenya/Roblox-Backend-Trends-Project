using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// Explicit one-shot only. Fetches one creator-games page and independently verifies up to
/// ten candidate IDs with games metadata before producing any catalog origin.
/// The source is not scheduled or paginated; all HTTP is subject to the common PG budget.
/// </summary>
public sealed class RobloxCreatorGamesLivePageClient(HttpClient httpClient,
    TimeProvider clock)
{
    private const int MaximumResponseBytes = 1024 * 1024;
    private const int MaximumMetadataIds = 10;

    public async Task<DiscoveryPageResult> FetchAsync(DiscoveryWorkRequest work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (work.Plan.SourceId != "roblox_developer" || work.Depth != 0
            || work.RouteKey != "roblox-developer")
        {
            throw new DiscoverySourceContractException("Unexpected creator discovery work.");
        }

        CreatorDiscoveryPayload payload;
        try
        {
            payload = JsonSerializer.Deserialize<CreatorDiscoveryPayload>(work.RequestJson)
                ?? throw new DiscoverySourceContractException("Missing creator work context.");
        }
        catch (JsonException exception)
        {
            throw new DiscoverySourceContractException("Invalid creator work context.", exception);
        }

        DiscoveryCreatorSeed seed = payload.Seed
            ?? throw new DiscoverySourceContractException("Missing retained creator seed.");
        if (!Enum.IsDefined(seed.Kind) || seed.CreatorId <= 0 || seed.ExampleUniverseId <= 0
            || work.SeedUniverseId != seed.ExampleUniverseId || seed.FetchedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new DiscoverySourceContractException("Invalid typed creator provenance.");
        }

        string id = seed.CreatorId.ToString(CultureInfo.InvariantCulture);
        Uri creatorUri = seed.Kind == DiscoveryCreatorKind.User
            ? new Uri($"https://games.roblox.com/v2/users/{id}/games?accessFilter=2&limit=10&sortOrder=Asc")
            : new Uri($"https://games.roblox.com/v2/groups/{id}/gamesV2?accessFilter=2&limit=10&sortOrder=Asc");
        string page = await GetBoundedJsonAsync(creatorUri, cancellationToken);
        var inspector = new RobloxCreatorGamesPageInspector();
        CreatorGamesPageEvidence evidence = inspector.Inspect(seed.Kind, seed.CreatorId, page);
        long[] ids = ExtractMetadataCandidates(page);
        if (ids.Length == 0)
        {
            return new DiscoveryPageResult([], [], evidence.HasNextPageCursor ? "partial" : "complete",
                evidence.HasNextPageCursor ? "creator_one_page_bound" : "creator_no_candidates");
        }

        Uri metadataUri = new("https://games.roblox.com/v1/games?universeIds="
            + string.Join(",", ids.Select(value => value.ToString(CultureInfo.InvariantCulture))));
        string metadata = await GetBoundedJsonAsync(metadataUri, cancellationToken);
        CreatorGamesProjection projection = new RobloxCreatorGamesOriginProjector()
            .Project(seed, page, metadata, "first-page", clock.GetUtcNow().UtcDateTime);
        bool incomplete = evidence.HasNextPageCursor
            || projection.Verification.DistinctCandidateIds > MaximumMetadataIds
            || projection.Verification.MissingProviderIds > 0
            || projection.Verification.ConflictingIds > 0
            || projection.Verification.MissingMetadata > 0
            || projection.Verification.WrongOwner > 0;
        return new DiscoveryPageResult(projection.Origins, [], incomplete ? "partial" : "complete",
            incomplete ? "creator_identity_or_page_bound" : null);
    }

    private static long[] ExtractMetadataCandidates(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        JsonElement rows = document.RootElement.GetProperty("data");
        var ids = new HashSet<long>();
        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("id", out JsonElement id) || id.ValueKind == JsonValueKind.Null)
                continue;
            if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out long candidate) || candidate <= 0)
                throw new DiscoverySourceContractException("Invalid creator-games provider ID.");
            if (row.TryGetProperty("universeId", out JsonElement explicitId)
                && explicitId.ValueKind != JsonValueKind.Null)
            {
                if (explicitId.ValueKind != JsonValueKind.Number
                    || !explicitId.TryGetInt64(out long explicitUniverse) || explicitUniverse <= 0)
                    throw new DiscoverySourceContractException("Invalid creator-games explicit UniverseId.");
                if (candidate != explicitUniverse) continue;
            }
            ids.Add(candidate);
            if (ids.Count == MaximumMetadataIds) break;
        }
        return [.. ids];
    }

    private async Task<string> GetBoundedJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != "games.roblox.com")
            throw new DiscoverySourceContractException("Creator request is not an approved HTTPS host.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using HttpResponseMessage response = await httpClient.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, linked.Token);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new RobloxSharedBudgetDeferredException("roblox_creator_429");
        if (!response.IsSuccessStatusCode)
            throw new DiscoveryLiveHttpException((int)response.StatusCode);
        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
            throw new DiscoverySourceContractException("Creator response exceeds the size limit.");
        await using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk, linked.Token)) != 0)
        {
            if (buffer.Length + count > MaximumResponseBytes)
                throw new DiscoverySourceContractException("Creator response exceeds the size limit.");
            buffer.Write(chunk, 0, count);
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
