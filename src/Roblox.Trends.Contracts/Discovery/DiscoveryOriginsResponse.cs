namespace Roblox.Trends.Application.Discovery;

public sealed record DiscoveryOriginsResponse(long UniverseId, IReadOnlyList<DiscoveryOrigin> Items,
	bool MoreMayExist, string Note);
