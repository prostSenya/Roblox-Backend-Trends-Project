using Roblox.Trends.Domain;

namespace Roblox.Trends.Application.Sources;

public sealed record CollectionRequest(IReadOnlyList<string> ExternalEntityIds, ObservationWindow Window, string? Region, string? Language, string? Checkpoint);
