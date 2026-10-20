namespace Roblox.Trends.Contracts;

public sealed record RobloxDiscoveryRunDto(Guid Id, string SourceId, string AdapterVersion, string Country, string Device,
	DateTime StartedAtUtc, DateTime CompletedAtUtc, string Status, IReadOnlyList<RobloxDiscoveryChartDto> Charts,
	IReadOnlyList<long> UniverseIds, DateTime? PersistedAtUtc = null, DateTime? ExpiresAtUtc = null,
	int? PlanVersion = null, string? CatalogVersion = null, RobloxDiscoveryCatalogAuditDto? CatalogAudit = null);
