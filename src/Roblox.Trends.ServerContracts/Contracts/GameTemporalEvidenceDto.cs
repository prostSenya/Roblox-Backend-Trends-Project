namespace Roblox.Trends.Contracts;

/// <summary>Actual observations behind a nominal seven-day delta; null values indicate unavailable evidence.</summary>
public sealed record GameTemporalEvidenceDto(
	DateTime ComparisonAtUtc,
	ObservationDto? Ccu,
	ObservationDto? VisitsCurrent,
	ObservationDto? VisitsBaseline,
	decimal? VisitsElapsedSeconds,
	decimal? BaselineOffsetSeconds,
	decimal? VisitsVelocityPerDay,
	bool? IsApproximateVisitsWindow,
	VisitsAccelerationEvidenceDto? Acceleration = null);
