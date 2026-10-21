namespace Roblox.Trends.Domain.Analytics;

/// <summary>
/// Score weights from design section 7.2. Every input is an already normalized 0..1
/// indicator from a comparable cohort. Missing components never redistribute their weights.
/// </summary>
public static class TrendScoreCalculator
{
	public const string AlgorithmVersion = ProductAnalyticsPolicy.Version;

	public static ScoreResult CalculatePopularity(
		decimal? ccu,
		decimal? visitsVelocity7d,
		decimal? youtubeActivity,
		decimal? searchInterest,
		decimal? influencerBreadth)
	{
		return Calculate(
			("ccu", ccu, 0.40m),
			("visits_velocity_7d", visitsVelocity7d, 0.25m),
			("youtube_activity", youtubeActivity, 0.20m),
			("search_interest", searchInterest, 0.10m),
			("influencer_breadth", influencerBreadth, 0.05m));
	}

	public static ScoreResult CalculateGrowth(
		decimal? visitsDelta7d,
		decimal? acceleration,
		decimal? newContentCount,
		decimal? creatorBreadthGrowth,
		decimal? searchDelta)
	{
		return Calculate(
			("visits_delta_7d", visitsDelta7d, 0.35m),
			("acceleration", acceleration, 0.25m),
			("new_content_count", newContentCount, 0.15m),
			("creator_breadth_growth", creatorBreadthGrowth, 0.15m),
			("search_delta", searchDelta, 0.10m));
	}

	public static ScoreResult CalculateExternalInterest(decimal? youtubeActivity, decimal? searchInterest)
	{
		return Calculate(
			("youtube_activity", youtubeActivity, 0.50m),
			("search_interest", searchInterest, 0.50m));
	}

	public static ScoreResult CalculateOpportunity(
		decimal? growthScore,
		decimal? externalInterestScore,
		decimal? competitionScore,
		decimal? freshnessScore,
		decimal? confidenceScore)
	{
		ValidateNormalized("competition_score", competitionScore);

		return Calculate(
			("growth_score", growthScore, 0.35m),
			("external_interest_score", externalInterestScore, 0.25m),
			("competition_score", 1m - competitionScore, 0.20m),
			("freshness_score", freshnessScore, 0.10m),
			("confidence_score", confidenceScore, 0.10m));
	}

	private static ScoreResult Calculate(params (string Key, decimal? Value, decimal Weight)[] components)
	{
		var missing = new List<string>();
		decimal score = 0m;

		foreach ((string key, decimal? value, decimal weight) in components)
		{
			ValidateNormalized(key, value);
			if (value is null)
			{
				missing.Add(key);
				continue;
			}

			score += value.Value * weight;
		}

		return new ScoreResult(missing.Count == 0 ? score : null, missing.AsReadOnly());
	}

	private static void ValidateNormalized(string key, decimal? value)
	{
		if (value < 0m || value > 1m)
		{
			throw new ArgumentOutOfRangeException(key, value, "Normalized components must be in the range 0..1.");
		}
	}
}
