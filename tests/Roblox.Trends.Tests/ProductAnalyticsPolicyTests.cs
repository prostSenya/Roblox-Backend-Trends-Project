using System.Globalization;
using Roblox.Trends.Domain.Analytics;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ProductAnalyticsPolicyTests
{
	private static readonly DateTime s_anchor = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

	[Theory]
	[InlineData(0, "1")]
	[InlineData(22.5, "0.5")]
	[InlineData(45, "0")]
	[InlineData(46, "0")]
	public void FreshnessUsesOfficialGameAgeWithoutRenewal(double ageDays, string expected) =>
		Assert.Equal(Parse(expected), ProductAnalyticsPolicy.CalculateFreshness(s_anchor, s_anchor.AddDays(-ageDays)));

	[Fact]
	public void FutureUnknownOrNonUtcCreationDoesNotProduceFreshness()
	{
		Assert.Null(ProductAnalyticsPolicy.CalculateFreshness(s_anchor, null));
		Assert.Null(ProductAnalyticsPolicy.CalculateFreshness(s_anchor, s_anchor.AddTicks(1)));
		Assert.Null(ProductAnalyticsPolicy.CalculateFreshness(s_anchor, DateTime.SpecifyKind(s_anchor, DateTimeKind.Unspecified)));
	}

	[Fact]
	public void OpportunityReferenceCasePreservesWeightsAndMissingSemantics()
	{
		Assert.Equal(.71m, TrendScoreCalculator.CalculateOpportunity(.8m, .6m, .25m, .5m, .8m).Value);
		ScoreResult missing = TrendScoreCalculator.CalculateOpportunity(.8m, .6m, .25m, null, .8m);
		Assert.Null(missing.Value);
		Assert.Equal(["freshness_score"], missing.MissingComponents);
		Assert.Null(ProductAnalyticsPolicy.CalculateCompetition(null, 1m));
		Assert.Equal(.5m, ProductAnalyticsPolicy.CalculateCompetition(.25m, .75m));
	}

	[Theory]
	[InlineData(10, 3, 2, 2, 2, true, "1", "high")]
	[InlineData(8, 3, 2, 2, 2, true, "0.8", "high")]
	[InlineData(8, 3, 2, 1, 2, true, "0.5", "medium")]
	[InlineData(10, 3, 2, 2, 1, true, "0.5", "medium")]
	[InlineData(10, 3, 2, 2, 0, true, "0", "low")]
	[InlineData(10, 3, 2, 2, 2, false, "0", "low")]
	public void ConfidenceUsesTheWeakestMeasuredCoverage(int components, int anchors, int youtube, int search,
		int origins, bool quality, string score, string label)
	{
		ProductConfidence result = ProductAnalyticsPolicy.EvaluateConfidence(components, anchors, youtube, search, origins, quality, true);
		Assert.Equal(Parse(score), result.Score);
		Assert.Equal(label, result.Label);
	}

	[Fact]
	public void NoEligibleObservationIsUnavailableRatherThanMeasuredZero()
	{
		ProductConfidence result = ProductAnalyticsPolicy.EvaluateConfidence(0, 0, 0, 0, 0, true, false);
		Assert.Null(result.Score);
		Assert.Equal("unavailable", result.Label);
		Assert.Throws<ArgumentOutOfRangeException>(() => ProductAnalyticsPolicy.EvaluateConfidence(11, 3, 2, 2, 2, true, true));
	}

	[Theory]
	[InlineData("100", "110", "0.8", "hot")]
	[InlineData("100", "110", "0.799999", "growing")]
	[InlineData("100", "90", "0.8", "cooling")]
	[InlineData("100", "90.0001", "0.8", "stable")]
	[InlineData("100", "109.9999", "0.8", "stable")]
	[InlineData("99", "110", "0.8", "emerging")]
	public void PhasesRespectExactSignedAndVolumeBoundaries(string previous, string current, string popularity, string expected)
	{
		ProductPhase result = ProductAnalyticsPolicy.EvaluatePhase(Parse(previous), Parse(current), .8m, Parse(popularity),
			true, false, true, true, false);
		Assert.Equal(expected, result.Phase);
	}

	[Fact]
	public void PositiveRankDoesNotReplaceIndependentConfirmationOrSignedGrowth()
	{
		ProductPhase unverified = ProductAnalyticsPolicy.EvaluatePhase(100m, 110m, 1m, 1m, true, false, true, false, false);
		Assert.Equal("insufficient_history", unverified.Phase);
		Assert.Equal("independent_confirmation_missing", unverified.Reason);
		Assert.Equal("cooling", ProductAnalyticsPolicy.EvaluatePhase(100m, 80m, 1m, 1m, true, false, true, true, false).Phase);
	}

	[Theory]
	[InlineData("1000", "growing")]
	[InlineData("10", "cooling")]
	public void ExtremeChangeRequiresScopedReviewBeforePhaseCanBeConfirmed(string current, string reviewedPhase)
	{
		ProductPhase pending = ProductAnalyticsPolicy.EvaluatePhase(100m, Parse(current), null, null, true, false, true, true, false);
		Assert.True(pending.PendingAnomalyReview);
		Assert.Equal("insufficient_history", pending.Phase);
		Assert.Equal(reviewedPhase, ProductAnalyticsPolicy.EvaluatePhase(100m, Parse(current), null, null,
			true, false, true, true, true).Phase);
	}

	[Fact]
	public void ReviewCannotRepairMissingCurrentOrCriticalCounterConflict()
	{
		Assert.Equal("insufficient_history", ProductAnalyticsPolicy.EvaluatePhase(100m, 110m, 1m, 1m, false, false, true, true, true).Phase);
		Assert.Equal("insufficient_history", ProductAnalyticsPolicy.EvaluatePhase(100m, 110m, 1m, 1m, true, true, true, true, true).Phase);
	}

	private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
