namespace Roblox.Trends.Contracts;

public sealed record RobloxDiscoverySortDto(string SortId, string DisplayName, string Kind, string? Genre,
	string EvidenceStatus, string? ReasonCode);

public sealed record RobloxDiscoveryGenreDto(string Name, string? SortId, string Status, string? ReasonCode);

public sealed record RobloxDiscoveryCatalogDto(string Version, DateTime ObservedAtUtc, string EvidenceUrl,
	string Country, string Device, IReadOnlyList<RobloxDiscoveryGenreDto> Genres, IReadOnlyList<RobloxDiscoverySortDto> Sorts);

public sealed record RobloxDiscoveryCatalogAuditDto(string Status, string? ReasonCode, DateTime FetchedAtUtc,
	int Pages, int SortsObserved, IReadOnlyList<string> ConfirmedSortIds);

public sealed record RobloxDiscoveryMembershipDto(string SortId, string Kind, string? SortGenre,
	int Position, DateTime? FetchedAtUtc, string? AppliedFilters, string Endpoint,
	string? GenreL1, string? GenreL2, string GenreSource, string? TaxonomyVersion = null);

public sealed record RobloxDiscoveryUniqueGameDto(long UniverseId, long? RootPlaceId, string Name,
	string? GenreL1, string? GenreL2, string? GenreSource, bool GenreConflict,
	IReadOnlyList<RobloxDiscoveryMembershipDto> Memberships, string? TaxonomyVersion = null);
