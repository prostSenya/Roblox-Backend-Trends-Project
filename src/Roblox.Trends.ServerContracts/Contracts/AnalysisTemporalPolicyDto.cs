namespace Roblox.Trends.Contracts;

public sealed record AnalysisTemporalPolicyDto(
	int MaximumCurrentAgeSeconds,
	int BaselineToleranceSeconds,
	int VisitsWindowSeconds,
	string BaselineSelection,
	string VelocityUnit,
	int? AccelerationWindowSeconds = null,
	string? AccelerationUnit = null,
	string? AccelerationBaselineSelection = null,
	int? PreviousIntervalMaximumDeviationSeconds = null);
