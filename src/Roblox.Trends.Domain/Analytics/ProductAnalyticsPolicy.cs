namespace Roblox.Trends.Domain.Analytics;

/// <summary>Accepted v7 pilot parameters. This heuristic has not passed representative calibration.</summary>
public static class ProductAnalyticsPolicy
{
	public const string Version = "v7-product-pilot";
	public const string CalibrationStatus = "not_validated";
	public const int FreshnessDays = 45;
	public const decimal CompetitionGamesWeight = 0.5m;
	public const decimal CompetitionOwnersWeight = 0.5m;
	public const decimal MinimumPreviousVisitsPerDay = 100m;
	public const decimal GrowthRelativeThreshold = 0.10m;
	public const decimal HotScoreThreshold = 0.8m;
	public const decimal AnomalyIncreaseFactor = 10m;
	public const decimal AnomalyRemainingFraction = 0.1m;
	public const decimal ConfidenceMediumThreshold = 0.5m;
	public const decimal ConfidenceHighThreshold = 0.8m;
	public const int MinimumAggregateGames = 3;
	public const int MinimumAggregateOwnerGroups = 2;
	public const decimal MinimumAggregateCoverage = 0.8m;
	public const decimal AggregatePhaseShare = 0.6m;
	public const int BaseComponentCount = 10;

	public static decimal? CalculateFreshness(DateTime comparisonAtUtc, DateTime? createdAtUtc)
	{
		if (comparisonAtUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("UTC comparison required.", nameof(comparisonAtUtc));
		}
		if (createdAtUtc is not DateTime created || created.Kind != DateTimeKind.Utc || created > comparisonAtUtc)
		{
			return null;
		}
		decimal ageDays = (comparisonAtUtc - created).Ticks / (decimal)TimeSpan.TicksPerDay;
		return Math.Max(0m, 1m - ageDays / FreshnessDays);
	}

	public static decimal? CalculateCompetition(decimal? normalizedPeerGames, decimal? normalizedPeerOwnerGroups)
	{
		ValidateCoverage(normalizedPeerGames);
		ValidateCoverage(normalizedPeerOwnerGroups);
		return CompetitionGamesWeight * normalizedPeerGames + CompetitionOwnersWeight * normalizedPeerOwnerGroups;
	}

	public static ProductConfidence EvaluateConfidence(int knownComponents, int robloxAnchors, int youtubeWindows,
		int searchWindows, int verifiedOriginGroups, bool qualityValid, bool hasEligibleObservations)
	{
		if (knownComponents is < 0 or > BaseComponentCount || robloxAnchors is < 0 or > 3
			|| youtubeWindows is < 0 or > 2 || searchWindows is < 0 or > 2 || verifiedOriginGroups < 0)
		{
			throw new ArgumentOutOfRangeException(nameof(knownComponents), "Coverage counts exceed their defined denominator.");
		}
		decimal components = knownComponents / (decimal)BaseComponentCount;
		decimal history = Math.Min(robloxAnchors / 3m, Math.Min(youtubeWindows / 2m, searchWindows / 2m));
		decimal independence = Math.Min(verifiedOriginGroups / 2m, 1m);
		decimal quality = qualityValid ? 1m : 0m;
		if (!hasEligibleObservations)
		{
			return new ProductConfidence(null, "unavailable", components, history, independence, quality);
		}
		decimal score = Math.Min(Math.Min(components, history), Math.Min(independence, quality));
		string label = score >= ConfidenceHighThreshold && history == 1m && independence == 1m && quality == 1m
			? "high" : score >= ConfidenceMediumThreshold && quality == 1m ? "medium" : "low";
		return new ProductConfidence(score, label, components, history, independence, quality);
	}

	public static ProductPhase EvaluatePhase(decimal? previousVisitsVelocity, decimal? currentVisitsVelocity,
		decimal? growthScore, decimal? popularityScore, bool currentValid, bool criticalQualityFailure,
		bool externalPositive, bool independentExternalConfirmation, bool anomalyConfirmed)
	{
		ValidateCoverage(growthScore);
		ValidateCoverage(popularityScore);
		if (previousVisitsVelocity < 0m || currentVisitsVelocity < 0m)
		{
			throw new ArgumentOutOfRangeException(nameof(currentVisitsVelocity), "Counter velocities must be nonnegative.");
		}
		if (!currentValid || criticalQualityFailure)
		{
			return new ProductPhase("insufficient_history", null, false, "phase_current_or_quality_invalid");
		}
		if (previousVisitsVelocity is decimal previous && previous >= MinimumPreviousVisitsPerDay
			&& currentVisitsVelocity is decimal current)
		{
			decimal relative = (current - previous) / previous;
			bool extreme = relative >= AnomalyIncreaseFactor - 1m || relative <= AnomalyRemainingFraction - 1m;
			if (extreme && !anomalyConfirmed)
			{
				return new ProductPhase("insufficient_history", relative, true, "extreme_change_requires_review");
			}
			if (relative <= -GrowthRelativeThreshold)
			{
				return new ProductPhase("cooling", relative, false, null);
			}
			if (relative >= GrowthRelativeThreshold)
			{
				if (!externalPositive || !independentExternalConfirmation)
				{
					return new ProductPhase("insufficient_history", relative, false, "independent_confirmation_missing");
				}
				string phase = growthScore >= HotScoreThreshold && popularityScore >= HotScoreThreshold ? "hot" : "growing";
				return new ProductPhase(phase, relative, false, null);
			}
			return new ProductPhase("stable", relative, false, null);
		}
		return currentVisitsVelocity > 0m && externalPositive
			? new ProductPhase("emerging", null, false, "phase_low_base_or_previous_window_missing")
			: new ProductPhase("insufficient_history", null, false, "phase_history_or_confirmation_missing");
	}

	private static void ValidateCoverage(decimal? value)
	{
		if (value < 0m || value > 1m)
		{
			throw new ArgumentOutOfRangeException(nameof(value), "Normalized value must be in range 0..1.");
		}
	}
}
