namespace Roblox.Trends.Contracts;

public sealed record ExternalCollectionRequestDto(string[] ExternalEntityIds, string? Query, int Limit = 50);
