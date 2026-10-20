using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// Strictly offline identity gate for a bounded creator-games page and a separate
/// games metadata response. Only IDs confirmed both as universes and as owned
/// by the explicitly typed creator are returned. No HTTP, jobs or persistence.
/// </summary>
public sealed class RobloxCreatorGamesIdentityVerifier
{
    private const int MaximumBodyBytes = 1024 * 1024;
    private const int MaximumPageItems = 100;

    public CreatorGamesIdentityReport Verify(DiscoveryCreatorKind creatorKind, long creatorId,
        string creatorPageJson, string gamesMetadataJson)
    {
        ArgumentNullException.ThrowIfNull(creatorPageJson);
        ArgumentNullException.ThrowIfNull(gamesMetadataJson);
        if (creatorId <= 0 || Encoding.UTF8.GetByteCount(creatorPageJson) > MaximumBodyBytes
            || Encoding.UTF8.GetByteCount(gamesMetadataJson) > MaximumBodyBytes)
        {
            throw new DiscoverySourceContractException("Invalid creator identity or oversized verification body.");
        }

        using var creatorDocument = JsonDocument.Parse(creatorPageJson, new JsonDocumentOptions { MaxDepth = 32 });
        using var metadataDocument = JsonDocument.Parse(gamesMetadataJson, new JsonDocumentOptions { MaxDepth = 32 });
        JsonElement creatorRows = ReadBoundedData(creatorDocument.RootElement, "creator page");
        JsonElement metadataRows = ReadBoundedData(metadataDocument.RootElement, "games metadata");

        // A duplicate or conflicting metadata identity cannot be used as evidence.
        var metadata = new Dictionary<long, (string? Kind, long? CreatorId)>();
        foreach (JsonElement row in metadataRows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
                throw new DiscoverySourceContractException("Games metadata contains a non-object row.");
            long? universeId = ReadId(row, "id");
            if (universeId is null)
                throw new DiscoverySourceContractException("Games metadata has no Universe ID.");
            if (!metadata.TryAdd(universeId.Value, ReadOwner(row)))
                throw new DiscoverySourceContractException("Duplicate Universe ID in games metadata.");
        }

        var requested = new HashSet<long>();
        var verified = new List<long>();
        int missingProviderIds = 0, conflictingIds = 0, missingMetadata = 0, wrongOwner = 0;
        string expectedKind = creatorKind.ToString();
        foreach (JsonElement row in creatorRows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
                throw new DiscoverySourceContractException("Creator games page contains a non-object row.");
            long? providerId = ReadId(row, "id");
            long? explicitUniverseId = ReadId(row, "universeId");
            if (providerId is null)
            {
                missingProviderIds++;
                continue;
            }
            // Never silently select between two contradictory source identities.
            if (explicitUniverseId is not null && explicitUniverseId != providerId)
            {
                conflictingIds++;
                continue;
            }
            if (!requested.Add(providerId.Value)) continue;
            if (!metadata.TryGetValue(providerId.Value, out var owner))
            {
                missingMetadata++;
                continue;
            }
            if (owner.Kind != expectedKind || owner.CreatorId != creatorId)
            {
                wrongOwner++;
                continue;
            }
            verified.Add(providerId.Value);
        }
        return new CreatorGamesIdentityReport(creatorKind, creatorId, requested.Count,
            verified, missingProviderIds, conflictingIds, missingMetadata, wrongOwner);
    }

    private static JsonElement ReadBoundedData(JsonElement root, string source)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out JsonElement data)
            || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() > MaximumPageItems)
        {
            throw new DiscoverySourceContractException($"Invalid bounded {source} data array.");
        }
        return data;
    }

    private static long? ReadId(JsonElement row, string property)
    {
        if (!row.TryGetProperty(property, out JsonElement id) || id.ValueKind == JsonValueKind.Null)
            return null;
        if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out long number) || number <= 0)
            throw new DiscoverySourceContractException($"Invalid {property} in creator identity verification.");
        return number;
    }

    private static (string? Kind, long? CreatorId) ReadOwner(JsonElement row)
    {
        if (!row.TryGetProperty("creator", out JsonElement creator) || creator.ValueKind != JsonValueKind.Object)
            return (null, null);
        string? kind = creator.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String
            ? type.GetString() : null;
        return (kind, ReadId(creator, "id"));
    }
}

/// <summary>Confirmed IDs apply only to this paired response; never a grant to crawl.</summary>
public sealed record CreatorGamesIdentityReport(DiscoveryCreatorKind Kind, long CreatorId,
    int DistinctCandidateIds, IReadOnlyList<long> VerifiedUniverseIds,
    int MissingProviderIds, int ConflictingIds, int MissingMetadata, int WrongOwner);
