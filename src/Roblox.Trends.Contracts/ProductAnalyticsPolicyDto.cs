namespace Roblox.Trends.Contracts;

/// <summary>Exact parameters recorded with v7 pilot snapshots, not a calibrated forecast.</summary>
public sealed record ProductAnalyticsPolicyDto(string Version, bool Experimental, string Scope,
	int FreshnessDays, decimal CompetitionGamesWeight, decimal CompetitionOwnersWeight,
	decimal MinimumPreviousVisitsPerDay, decimal GrowthRelativeThreshold, decimal HotScoreThreshold,
	decimal AnomalyIncreaseFactor, decimal AnomalyRemainingFraction, decimal ConfidenceMediumThreshold,
	decimal ConfidenceHighThreshold, int MinimumAggregateGames, int MinimumAggregateOwnerGroups,
	decimal MinimumAggregateCoverage, decimal AggregatePhaseShare, string NormalizationPolicy,
	string MissingPolicy, string ConfidenceRule, string CompetitionRule, string PhaseRule, string CalibrationStatus);
