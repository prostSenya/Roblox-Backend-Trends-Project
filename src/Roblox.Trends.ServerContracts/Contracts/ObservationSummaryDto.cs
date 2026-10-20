namespace Roblox.Trends.Contracts;

public sealed record ObservationSummaryDto(
	string MetricKey,
	string UnitScale,
	decimal? LatestValue,
	DateTime? ObservedAtUtc,
	string DataQuality);
