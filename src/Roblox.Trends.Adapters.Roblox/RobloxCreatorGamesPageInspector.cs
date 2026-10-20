using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// Offline inspection of the creator-games endpoints. The documented route is not sufficient
/// evidence that response data[].id maps to UniverseId; no DiscoveryOrigin is produced here.
/// </summary>
public sealed class RobloxCreatorGamesPageInspector
{
    private const int MaximumResponseBytes = 1024 * 1024;
    private const int MaximumPageEntries = 100;

    public CreatorGamesPageEvidence Inspect(DiscoveryCreatorKind kind, long creatorId, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (creatorId <= 0 || Encoding.UTF8.GetByteCount(json) > MaximumResponseBytes)
        {
            throw new DiscoverySourceContractException("Invalid creator ID or oversized creator response.");
        }
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out JsonElement data)
            || data.ValueKind != JsonValueKind.Array)
        {
            throw new DiscoverySourceContractException("Creator games response has no data array.");
        }
        if (data.GetArrayLength() > MaximumPageEntries)
        {
            throw new DiscoverySourceContractException("Creator games page exceeds the bounded entry limit.");
        }

        var providerIds = new HashSet<long>();
        var explicitUniverseIds = new HashSet<long>();
        int missingProviderIds = 0;
        int missingExplicitUniverseIds = 0;
        int conflictingIds = 0;
        foreach (JsonElement game in data.EnumerateArray())
        {
            if (game.ValueKind != JsonValueKind.Object)
            {
                throw new DiscoverySourceContractException("Non-object creator game entry.");
            }
            long? providerId = ReadOptionalPositiveId(game, "id");
            long? universeId = ReadOptionalPositiveId(game, "universeId");
            if (providerId is { } candidate) providerIds.Add(candidate);
            else missingProviderIds++;
            if (universeId is { } explicitId) explicitUniverseIds.Add(explicitId);
            else missingExplicitUniverseIds++;
            if (providerId.HasValue && universeId.HasValue && providerId != universeId)
            {
                conflictingIds++;
            }
        }
        bool cursorPresent = false;
        if (root.TryGetProperty("nextPageCursor", out JsonElement cursor)
            && cursor.ValueKind != JsonValueKind.Null)
        {
            if (cursor.ValueKind != JsonValueKind.String)
            {
                throw new DiscoverySourceContractException("Invalid creator page cursor type.");
            }
            string? token = cursor.GetString();
            if (!string.IsNullOrEmpty(token))
            {
                DiscoverySourcePlanner.ValidateCursor(token);
                cursorPresent = true;
            }
        }
        return new CreatorGamesPageEvidence(kind, creatorId, data.GetArrayLength(),
            providerIds.Count, explicitUniverseIds.Count, missingProviderIds,
            missingExplicitUniverseIds, conflictingIds, cursorPresent,
            // No provider ID is approved for catalog ingestion without identity verification.
            false);
    }

    private static long? ReadOptionalPositiveId(JsonElement game, string property)
    {
        if (!game.TryGetProperty(property, out JsonElement value)
            || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out long id) || id <= 0)
        {
            throw new DiscoverySourceContractException($"Invalid creator game {property} identity.");
        }
        return id;
    }
}

public sealed record CreatorGamesPageEvidence(DiscoveryCreatorKind Kind, long CreatorId,
    int Entries, int DistinctProviderIds, int DistinctExplicitUniverseIds,
    int MissingProviderIds, int MissingExplicitUniverseIds, int ConflictingIds,
    bool HasNextPageCursor, bool ValidatedForCatalogIngestion);
