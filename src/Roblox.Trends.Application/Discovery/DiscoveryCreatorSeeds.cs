namespace Roblox.Trends.Application.Discovery;

/// <summary>
/// Owner metadata from an explicitly typed provider response, not inferred from creator name.
/// User/Group numeric IDs occupy different namespaces and must not be interchanged.
/// </summary>
public enum DiscoveryCreatorKind
{
    User,
    Group
}

public sealed record DiscoveryCreatorSeed(DiscoveryCreatorKind Kind, long CreatorId,
    long ExampleUniverseId, string OriginKey, DateTime FetchedAtUtc);

/// <summary>Read-only, retained evidence. Reading seeds never schedules network requests.</summary>
public interface IDiscoveryCreatorSeedSource
{
    Task<IReadOnlyList<DiscoveryCreatorSeed>> ReadTypedCreatorsAsync(int limit,
        CancellationToken cancellationToken);
}
