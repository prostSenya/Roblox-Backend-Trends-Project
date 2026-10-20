namespace Roblox.Trends.Contracts;

public sealed record ObservationDto(
	string SourceId,
	string ExternalEntityId,
	string EntityKind,
	string MetricKey,
	decimal Value,
	string UnitScale,
	DateTime WindowStartUtc,
	DateTime WindowEndUtc,
	DateTime ObservedAtUtc,
	DateTime CollectedAtUtc,
	string? Region,
	string? Language,
	string DataQuality,
	string Provenance,
	string AdapterVersion);
