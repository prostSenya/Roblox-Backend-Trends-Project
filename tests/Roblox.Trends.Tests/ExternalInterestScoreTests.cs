using Roblox.Trends.Domain.Analytics;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ExternalInterestScoreTests
{
	[Theory]
	[InlineData("0", "0", "0")]
	[InlineData("1", "1", "1")]
	[InlineData("1", "0", "0.5")]
	[InlineData("0", "1", "0.5")]
	[InlineData("0.2", "0.6", "0.4")]
	[InlineData("0.9", "0.3", "0.6")]
	public void CompleteComponentsUseEqualWeightsWithinTheExistingNormalizedScale(string youtube, string search, string expected)
	{
		ScoreResult result = TrendScoreCalculator.CalculateExternalInterest(Parse(youtube), Parse(search));

		Assert.Equal(Parse(expected), result.Value);
		Assert.Empty(result.MissingComponents);
	}

	[Theory]
	[InlineData(null, "1", "youtube_activity")]
	[InlineData("1", null, "search_interest")]
	[InlineData(null, "0", "youtube_activity")]
	[InlineData("0", null, "search_interest")]
	public void MissingComponentLeavesTheScoreUnknownWithoutRedistributingItsWeight(string? youtube, string? search, string missing)
	{
		ScoreResult result = TrendScoreCalculator.CalculateExternalInterest(Parse(youtube), Parse(search));

		Assert.Null(result.Value);
		Assert.Equal(new[] { missing }, result.MissingComponents);
	}

	[Fact]
	public void BothMissingComponentsAreReportedInFormulaOrder()
	{
		ScoreResult result = TrendScoreCalculator.CalculateExternalInterest(null, null);

		Assert.Null(result.Value);
		Assert.Equal(new[] { "youtube_activity", "search_interest" }, result.MissingComponents);
	}

	[Theory]
	[InlineData("-0.0001", null, "youtube_activity")]
	[InlineData("1.0001", null, "youtube_activity")]
	[InlineData(null, "-0.0001", "search_interest")]
	[InlineData(null, "1.0001", "search_interest")]
	[InlineData("-1", "1", "youtube_activity")]
	[InlineData("1", "2", "search_interest")]
	public void OutOfRangeComponentIsRejectedEvenIfTheOtherComponentIsMissing(string? youtube, string? search, string invalid)
	{
		ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
			TrendScoreCalculator.CalculateExternalInterest(Parse(youtube), Parse(search)));

		Assert.Equal(invalid, exception.ParamName);
	}

	private static decimal? Parse(string? value) => value is null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
