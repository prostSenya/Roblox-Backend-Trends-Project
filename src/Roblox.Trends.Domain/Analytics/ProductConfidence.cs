namespace Roblox.Trends.Domain.Analytics;

public sealed record ProductConfidence(decimal? Score, string Label, decimal ComponentsCoverage,
	decimal HistoryCoverage, decimal IndependenceCoverage, decimal QualityCoverage);
