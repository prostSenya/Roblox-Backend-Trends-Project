namespace Roblox.Trends.Contracts;

/// <summary>Change in daily Visits velocity between adjacent observed nominal weeks.</summary>
public sealed record VisitsAccelerationEvidenceDto(
	ObservationDto? PreviousBaseline,
	decimal? PreviousElapsedSeconds,
	decimal? PreviousBaselineOffsetSeconds,
	decimal? PreviousVelocityPerDay,
	decimal? VelocityChangePerDay,
	bool? IsApproximateWindow,
	IReadOnlyList<string> Limitations);
