using Roblox.Trends.Domain.Analytics;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class AnalyticsTests
{
	[Fact]
	public void NormalizeUsesMinMaxAndAcceptsNegativeDerivedMetrics()
	{
		var values = new Dictionary<long, decimal>
		{
			[10] = -10m,
			[20] = 0m,
			[30] = 30m
		};

		NormalizationResult result = MetricNormalizer.NormalizeWithReason(values);

		Assert.Null(result.UnavailableReason);
		Assert.Equal(0m, result.Values[10]);
		Assert.Equal(0.25m, result.Values[20]);
		Assert.Equal(1m, result.Values[30]);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(3)]
	public void NormalizeExplainsInsufficientComparisonForEmptySingleOrConstantCohort(int count)
	{
		var values = Enumerable.Range(1, count).ToDictionary(index => (long)index, _ => 42m);

		NormalizationResult result = MetricNormalizer.NormalizeWithReason(values);

		Assert.Equal(MetricNormalizer.InsufficientComparison, result.UnavailableReason);
		Assert.Equal(count, result.Values.Count);
		Assert.All(result.Values.Values, Assert.Null);
	}

	[Fact]
	public void NormalizePreservesTiesInVariableCohort()
	{
		var values = new Dictionary<long, decimal> { [1] = 10m, [2] = 10m, [3] = 20m };

		IReadOnlyDictionary<long, decimal?> result = MetricNormalizer.Normalize(values);

		Assert.Equal(0m, result[1]);
		Assert.Equal(result[1], result[2]);
		Assert.Equal(1m, result[3]);
	}

	[Fact]
	public void NormalizeReproducesValuesAndOrderRegardlessOfInputOrder()
	{
		var values = new Dictionary<long, decimal> { [3] = 70m, [1] = 10m, [2] = 25m };
		var reversed = values.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value);

		IReadOnlyDictionary<long, decimal?> first = MetricNormalizer.Normalize(values);
		IReadOnlyDictionary<long, decimal?> second = MetricNormalizer.Normalize(reversed);

		Assert.Equal(first.ToArray(), second.ToArray());
		Assert.Equal(new long[] { 1, 2, 3 }, first.Keys);
		Assert.Equal(0.25m, first[2]);
		Assert.All(first.Values, value => Assert.InRange(value!.Value, 0m, 1m));
	}

	[Fact]
	public void NormalizeHandlesTheEntireDecimalRangeWithoutOverflow()
	{
		var values = new Dictionary<long, decimal>
		{
			[1] = decimal.MinValue,
			[2] = 0m,
			[3] = decimal.MaxValue
		};

		IReadOnlyDictionary<long, decimal?> result = MetricNormalizer.Normalize(values);

		Assert.Equal(0m, result[1]);
		Assert.Equal(0.5m, result[2]);
		Assert.Equal(1m, result[3]);
	}

	[Fact]
	public void NormalizeRejectsNullInput()
	{
		Assert.Throws<ArgumentNullException>(() => MetricNormalizer.Normalize(null!));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	public void PopularityUsesEveryDocumentedWeight(int component)
	{
		decimal[] expectedWeights = [0.40m, 0.25m, 0.20m, 0.10m, 0.05m];
		decimal?[] values = [0m, 0m, 0m, 0m, 0m];
		values[component] = 1m;

		ScoreResult result = TrendScoreCalculator.CalculatePopularity(values[0], values[1], values[2], values[3], values[4]);

		Assert.Equal(expectedWeights[component], result.Value);
		Assert.Empty(result.MissingComponents);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	public void GrowthUsesEveryDocumentedWeight(int component)
	{
		decimal[] expectedWeights = [0.35m, 0.25m, 0.15m, 0.15m, 0.10m];
		decimal?[] values = [0m, 0m, 0m, 0m, 0m];
		values[component] = 1m;

		ScoreResult result = TrendScoreCalculator.CalculateGrowth(values[0], values[1], values[2], values[3], values[4]);

		Assert.Equal(expectedWeights[component], result.Value);
		Assert.Empty(result.MissingComponents);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	public void OpportunityUsesEveryDocumentedWeightAndInvertsCompetition(int component)
	{
		decimal[] expectedWeights = [0.35m, 0.25m, 0.20m, 0.10m, 0.10m];
		decimal?[] values = [0m, 0m, 1m, 0m, 0m];
		values[component] = component == 2 ? 0m : 1m;

		ScoreResult result = TrendScoreCalculator.CalculateOpportunity(values[0], values[1], values[2], values[3], values[4]);

		Assert.Equal(expectedWeights[component], result.Value);
		Assert.Empty(result.MissingComponents);
	}

	[Fact]
	public void PopularityReturnsNullAndAllMissingKeysWithoutRedistributingWeights()
	{
		ScoreResult result = TrendScoreCalculator.CalculatePopularity(1m, null, 1m, null, 1m);

		Assert.Null(result.Value);
		Assert.Equal(new[] { "visits_velocity_7d", "search_interest" }, result.MissingComponents);
	}

	[Fact]
	public void GrowthReturnsNullAndAllMissingKeysWithoutRedistributingWeights()
	{
		ScoreResult result = TrendScoreCalculator.CalculateGrowth(null, 1m, null, null, 1m);

		Assert.Null(result.Value);
		Assert.Equal(new[] { "visits_delta_7d", "new_content_count", "creator_breadth_growth" }, result.MissingComponents);
	}

	[Fact]
	public void OpportunityCannotInventConfidenceOrCompetition()
	{
		ScoreResult result = TrendScoreCalculator.CalculateOpportunity(1m, 1m, null, 1m, null);

		Assert.Null(result.Value);
		Assert.Equal(new[] { "competition_score", "confidence_score" }, result.MissingComponents);
	}

	[Fact]
	public void ScoresAcceptZeroAndOneAsCompleteMeasurements()
	{
		Assert.Equal(0m, TrendScoreCalculator.CalculatePopularity(0m, 0m, 0m, 0m, 0m).Value);
		Assert.Equal(1m, TrendScoreCalculator.CalculatePopularity(1m, 1m, 1m, 1m, 1m).Value);
		Assert.Equal(0m, TrendScoreCalculator.CalculateGrowth(0m, 0m, 0m, 0m, 0m).Value);
		Assert.Equal(1m, TrendScoreCalculator.CalculateGrowth(1m, 1m, 1m, 1m, 1m).Value);
		Assert.Equal(0m, TrendScoreCalculator.CalculateOpportunity(0m, 0m, 1m, 0m, 0m).Value);
		Assert.Equal(1m, TrendScoreCalculator.CalculateOpportunity(1m, 1m, 0m, 1m, 1m).Value);
	}

	[Theory]
	[InlineData(-1)]
	[InlineData(2)]
	public void EveryScoreRejectsEveryOutOfRangeComponentEvenWithOtherInputsMissing(int invalidValue)
	{
		Func<decimal?[], ScoreResult>[] calculators =
		[
			values => TrendScoreCalculator.CalculatePopularity(values[0], values[1], values[2], values[3], values[4]),
			values => TrendScoreCalculator.CalculateGrowth(values[0], values[1], values[2], values[3], values[4]),
			values => TrendScoreCalculator.CalculateOpportunity(values[0], values[1], values[2], values[3], values[4])
		];

		foreach (Func<decimal?[], ScoreResult> calculate in calculators)
		{
			for (int component = 0; component < 5; component++)
			{
				var values = new decimal?[5];
				values[component] = invalidValue;

				Assert.Throws<ArgumentOutOfRangeException>(() => calculate(values));
			}
		}
	}
}
