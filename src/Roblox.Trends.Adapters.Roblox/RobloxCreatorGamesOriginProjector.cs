using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// Offline projection only. A developer origin is emitted exclusively for IDs
/// checked against a separate games-metadata response and an exact typed owner.
/// Nothing here enables network access, enqueueing, or catalog ingestion.
/// </summary>
public sealed class RobloxCreatorGamesOriginProjector
{
    private readonly RobloxCreatorGamesIdentityVerifier _verifier = new();

    public CreatorGamesProjection Project(DiscoveryCreatorSeed seed, string creatorPageJson,
        string gamesMetadataJson, string pageKey, DateTime fetchedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(seed);
        if (fetchedAtUtc.Kind != DateTimeKind.Utc || string.IsNullOrWhiteSpace(pageKey)
            || pageKey.Length > 128 || pageKey.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(seed.OriginKey) || seed.OriginKey.Length > 256)
        {
            throw new ArgumentException("Invalid creator page provenance or timestamp.");
        }
        CreatorGamesIdentityReport verification = _verifier.Verify(seed.Kind, seed.CreatorId,
            creatorPageJson, gamesMetadataJson);
        var origins = new List<DiscoveryOrigin>(verification.VerifiedUniverseIds.Count);
        int position = 1;
        foreach (long universeId in verification.VerifiedUniverseIds)
        {
            string hashMaterial = $"roblox_developer\n{seed.Kind}\n{seed.CreatorId}\n{seed.OriginKey}\n{pageKey}\n{universeId}";
            string originKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashMaterial)))
                .ToLowerInvariant();
            string evidenceJson = JsonSerializer.Serialize(new
            {
                CreatorKind = seed.Kind.ToString(),
                seed.CreatorId,
                ProviderUniverseId = universeId,
                VerifiedAgainstGamesMetadata = true,
                VerifiedOwnerMatch = true,
                CreatorEndpointPage = pageKey,
                ParentOriginKey = seed.OriginKey
            });
            origins.Add(new DiscoveryOrigin(universeId, "roblox_developer", originKey,
                fetchedAtUtc, evidenceJson, SeedUniverseId: seed.ExampleUniverseId,
                Position: position++, PathJson: JsonSerializer.Serialize(new
                {
                    seed.Kind, seed.CreatorId, seed.ExampleUniverseId, seed.OriginKey, pageKey
                })));
        }
        return new CreatorGamesProjection(verification, origins);
    }
}

public sealed record CreatorGamesProjection(CreatorGamesIdentityReport Verification,
    IReadOnlyList<DiscoveryOrigin> Origins);
