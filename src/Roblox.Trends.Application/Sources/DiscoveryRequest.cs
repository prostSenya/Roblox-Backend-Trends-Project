namespace Roblox.Trends.Application.Sources;

public sealed record DiscoveryRequest(string? Query, IReadOnlyList<string> ExternalEntityIds, int Limit, string? Checkpoint);
