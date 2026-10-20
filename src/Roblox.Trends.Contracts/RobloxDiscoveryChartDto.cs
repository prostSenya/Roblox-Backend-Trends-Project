namespace Roblox.Trends.Contracts;

public sealed record RobloxDiscoveryChartDto(string SortId, string? DisplayName, string Status, string Coverage,
	string? ReasonCode, string? AppliedFilters, DateTime? FetchedAtUtc, string Endpoint, int PageCount,
	string? ContinuationToken, bool CanConfirmAbsence, IReadOnlyList<RobloxDiscoveryGameDto> Games, string? Kind = null, string? SortGenre = null);
