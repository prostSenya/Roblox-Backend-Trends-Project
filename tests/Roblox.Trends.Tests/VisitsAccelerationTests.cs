using System.Text.Json;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class VisitsAccelerationTests
{
	private static readonly DateTime s_anchor = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

	[Theory]
	[InlineData(0, 70, 210, 10)]
	[InlineData(0, 140, 210, -10)]
	[InlineData(0, 70, 140, 0)]
	[InlineData(100, 100, 100, 0)]
	public void VelocityChangeCanBePositiveNegativeOrZero(int oldest, int weekly, int latest, int expected)
	{
		ObservationDto previous = Visits(oldest, s_anchor.AddDays(-14));
		ObservationDto baseline = Visits(weekly, s_anchor.AddDays(-7));
		ObservationDto current = Visits(latest, s_anchor);
		VisitsAccelerationEvidenceDto result = Build([previous, baseline, current], current, baseline);
		Assert.Equal(expected, result.VelocityChangePerDay);
		Assert.Equal((weekly - oldest) / 7m, result.PreviousVelocityPerDay);
		Assert.Equal(604800m, result.PreviousElapsedSeconds);
		Assert.Equal(0m, result.PreviousBaselineOffsetSeconds);
		Assert.False(result.IsApproximateWindow);
		Assert.Empty(result.Limitations);
	}

	[Theory]
	[InlineData(-900, true)]
	[InlineData(900, true)]
	[InlineData(-901, false)]
	[InlineData(901, false)]
	public void ThirdBaselineToleranceHasInclusiveFifteenMinuteBound(int seconds, bool available)
	{
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14).AddSeconds(seconds));
		ObservationDto baseline = Visits(70m, s_anchor.AddDays(-7));
		ObservationDto current = Visits(210m, s_anchor);
		VisitsAccelerationEvidenceDto result = Build([previous], current, baseline);
		Assert.Equal(available, result.VelocityChangePerDay.HasValue);
		Assert.Equal(available ? previous : null, result.PreviousBaseline);
		Assert.Equal(available ? (decimal)seconds : null, result.PreviousBaselineOffsetSeconds);
	}

	[Fact]
	public void ThirdBaselineTargetsCurrentMinusFourteenDaysRatherThanWeeklyBaselineMinusSeven()
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7).AddMinutes(15));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14).AddMinutes(-15));
		VisitsAccelerationEvidenceDto result = Build([previous], current, baseline);
		Assert.Equal(previous, result.PreviousBaseline);
		Assert.Equal(7m * 86400m + 1800m, result.PreviousElapsedSeconds);
		Assert.Equal(140m / (7m + 30m / 1440m), result.PreviousVelocityPerDay);
		decimal expected = 160m / (7m - 15m / 1440m) - 140m / (7m + 30m / 1440m);
		Assert.Equal(expected, result.VelocityChangePerDay);
		Assert.True(result.IsApproximateWindow);
		Assert.Contains("acceleration_approximate_windows", result.Limitations);
	}

	[Fact]
	public void NearestThirdBaselineWinsAndEquidistantTieUsesEarlier()
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto earlier = Visits(0m, s_anchor.AddDays(-14).AddMinutes(-5));
		ObservationDto later = Visits(10m, s_anchor.AddDays(-14).AddMinutes(5));
		VisitsAccelerationEvidenceDto result = Build([later, earlier], current, baseline);
		Assert.Equal(earlier, result.PreviousBaseline);
		Assert.Equal(-300m, result.PreviousBaselineOffsetSeconds);
	}

	[Fact]
	public void ThirdPointConflictsNeverFallBackToFartherUsableCandidate()
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto nearest = Visits(10m, s_anchor.AddDays(-14));
		VisitsAccelerationEvidenceDto result = Build([nearest, nearest with { Value = 11m },
			Visits(0m, s_anchor.AddDays(-14).AddMinutes(-5))], current, baseline);
		Assert.Null(result.PreviousBaseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_conflicting_measurements", result.Limitations);
	}

	[Theory]
	[InlineData(-10)]
	[InlineData(-3)]
	public void ConflictsAnywhereInTwoWeekHistoryInvalidateAcceleration(int day)
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		ObservationDto point = Visits(day == -10 ? 100m : 200m, s_anchor.AddDays(day));
		VisitsAccelerationEvidenceDto result = Build([previous, point, point with { Value = point.Value + 1m }], current, baseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Equal(previous, result.PreviousBaseline);
		Assert.NotNull(result.PreviousElapsedSeconds);
		Assert.Contains("acceleration_conflicting_measurements", result.Limitations);
	}

	[Theory]
	[InlineData(-10, 150)]
	[InlineData(-3, 350)]
	public void RecoveredCounterResetAnywhereStillInvalidatesAcceleration(int day, int intermediate)
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		VisitsAccelerationEvidenceDto result = Build([Visits(0m, s_anchor.AddDays(-14)), Visits(intermediate, s_anchor.AddDays(day))], current, baseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_counter_decreased", result.Limitations);
	}

	[Theory]
	[InlineData("previous")]
	[InlineData("baseline")]
	[InlineData("current")]
	[InlineData("intermediate")]
	public void AdapterVersionsMustAgreeAcrossEntireHistory(string changed)
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		ObservationDto intermediate = Visits(100m, s_anchor.AddDays(-10));
		current = changed == "current" ? current with { AdapterVersion = "v2" } : current;
		baseline = changed == "baseline" ? baseline with { AdapterVersion = "v2" } : baseline;
		previous = changed == "previous" ? previous with { AdapterVersion = "v2" } : previous;
		intermediate = changed == "intermediate" ? intermediate with { AdapterVersion = "v2" } : intermediate;
		VisitsAccelerationEvidenceDto result = Build([previous, intermediate], current, baseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_incompatible_adapter_version", result.Limitations);
	}

	[Theory]
	[InlineData("")]
	[InlineData(" ")]
	public void EmptyAdapterVersionIsNotEvidenceOfCompatibility(string version)
	{
		ObservationDto current = Visits(300m, s_anchor) with { AdapterVersion = version };
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7)) with { AdapterVersion = version };
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14)) with { AdapterVersion = version };
		VisitsAccelerationEvidenceDto result = Build([previous], current, baseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_incompatible_adapter_version", result.Limitations);
	}

	[Theory]
	[InlineData("current", "acceleration_current_missing")]
	[InlineData("baseline", "acceleration_weekly_baseline_missing")]
	[InlineData("previous", "acceleration_previous_baseline_missing")]
	public void MissingEndpointsHaveExplicitReasons(string missing, string reason)
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		VisitsAccelerationEvidenceDto result = Build(missing == "previous" ? [] : [previous],
			missing == "current" ? null : current, missing == "baseline" ? null : baseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains(reason, result.Limitations);
	}

	[Theory]
	[InlineData(900, true)]
	[InlineData(901, false)]
	public void CurrentMeasurementMustBeFreshAtComparison(int ageSeconds, bool available)
	{
		DateTime currentTime = s_anchor.AddSeconds(-ageSeconds);
		ObservationDto current = Visits(300m, currentTime);
		ObservationDto baseline = Visits(140m, currentTime.AddDays(-7));
		VisitsAccelerationEvidenceDto result = Build([Visits(0m, currentTime.AddDays(-14))], current, baseline);
		Assert.Equal(available, result.VelocityChangePerDay.HasValue);
		if (!available)
		{
			Assert.Contains("acceleration_current_stale", result.Limitations);
		}
	}

	[Theory]
	[InlineData("entity")]
	[InlineData("region")]
	[InlineData("language")]
	public void ThirdBaselineMustMatchEntityAndMeasurementScope(string mismatch)
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		previous = mismatch switch
		{
			"entity" => previous with { ExternalEntityId = "2" },
			"region" => previous with { Region = "US" },
			_ => previous with { Language = "en" }
		};
		VisitsAccelerationEvidenceDto result = Build([previous], current, baseline);
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_previous_baseline_missing", result.Limitations);
	}

	[Fact]
	public void MatchingRegionalLanguageScopeIsValidAndUnrelatedHistoryIsIgnored()
	{
		ObservationDto current = Visits(300m, s_anchor) with { Region = "US", Language = "en" };
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7)) with { Region = "US", Language = "en" };
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14)) with { Region = "US", Language = "en" };
		ObservationDto unrelated = Visits(999m, s_anchor.AddDays(-10));
		Assert.NotNull(Build([previous, unrelated], current, baseline).VelocityChangePerDay);
	}

	[Theory]
	[InlineData("fractional")]
	[InlineData("negative")]
	[InlineData("source")]
	[InlineData("unit")]
	[InlineData("quality")]
	[InlineData("window")]
	[InlineData("non_utc")]
	[InlineData("collected_before_observed")]
	[InlineData("collected_after_capture")]
	public void InvalidThirdObservationsDoNotBecomeBaselines(string invalid)
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		previous = invalid switch
		{
			"fractional" => previous with { Value = 0.1m },
			"negative" => previous with { Value = -1m },
			"source" => previous with { SourceId = "youtube" },
			"unit" => previous with { UnitScale = "thousands" },
			"quality" => previous with { DataQuality = "estimated" },
			"window" => previous with { WindowStartUtc = previous.ObservedAtUtc.AddDays(-1) },
			"non_utc" => previous with { ObservedAtUtc = DateTime.SpecifyKind(previous.ObservedAtUtc, DateTimeKind.Unspecified) },
			"collected_before_observed" => previous with { CollectedAtUtc = previous.ObservedAtUtc.AddTicks(-1) },
			_ => previous with { CollectedAtUtc = s_anchor.AddTicks(1) }
		};
		Assert.Null(Build([previous], current, baseline).VelocityChangePerDay);
	}

	[Fact]
	public void HistoricalAnchorAcceptsLaterCollectionUpToCapturedTime()
	{
		DateTime captured = s_anchor.AddHours(1);
		ObservationDto current = Visits(300m, s_anchor) with { CollectedAtUtc = captured };
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7)) with { CollectedAtUtc = captured };
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14)) with { CollectedAtUtc = captured };
		VisitsAccelerationEvidenceDto result = VisitsAccelerationBuilder.Build([previous], current, baseline, s_anchor, captured);
		Assert.NotNull(result.VelocityChangePerDay);
	}

	[Fact]
	public void ObservationsAfterComparisonRemainIneligibleEvenWhenCollectedBeforeCapture()
	{
		ObservationDto current = Visits(300m, s_anchor.AddMinutes(1));
		VisitsAccelerationEvidenceDto result = VisitsAccelerationBuilder.Build([], current,
			Visits(140m, s_anchor.AddDays(-7)), s_anchor, s_anchor.AddHours(1));
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_current_invalid", result.Limitations);
	}

	[Theory]
	[InlineData("comparison_non_utc")]
	[InlineData("capture_non_utc")]
	[InlineData("capture_before_comparison")]
	public void ComparisonAndCaptureMustBeOrderedUtc(string invalid)
	{
		DateTime comparison = invalid == "comparison_non_utc" ? DateTime.SpecifyKind(s_anchor, DateTimeKind.Unspecified) : s_anchor;
		DateTime captured = invalid switch
		{
			"capture_non_utc" => DateTime.SpecifyKind(s_anchor, DateTimeKind.Unspecified),
			"capture_before_comparison" => s_anchor.AddTicks(-1),
			_ => s_anchor
		};
		VisitsAccelerationEvidenceDto result = VisitsAccelerationBuilder.Build([], null, null, comparison, captured);
		Assert.Contains("acceleration_comparison_time_invalid", result.Limitations);
	}

	[Fact]
	public void CallerCannotSupplyWeeklyBaselineOutsideTolerance()
	{
		VisitsAccelerationEvidenceDto result = Build([Visits(0m, s_anchor.AddDays(-14))], Visits(300m, s_anchor),
			Visits(140m, s_anchor.AddDays(-7).AddMinutes(16)));
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_weekly_baseline_invalid", result.Limitations);
	}

	[Fact]
	public void DecimalExtremesAreComputedWithoutOverflowOrLossThroughDouble()
	{
		ObservationDto current = Visits(decimal.MaxValue, s_anchor);
		ObservationDto baseline = Visits(decimal.MaxValue - 1m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		VisitsAccelerationEvidenceDto result = Build([previous], current, baseline);
		Assert.Equal((decimal.MaxValue - 1m) / 7m, result.PreviousVelocityPerDay);
		Assert.Equal(1m / 7m - (decimal.MaxValue - 1m) / 7m, result.VelocityChangePerDay);
		Assert.DoesNotContain("acceleration_arithmetic_overflow", result.Limitations);
	}

	[Fact]
	public void DuplicateObservationsDoNotChangeResultAndOrderingIsDeterministic()
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		ObservationDto laterCollection = previous with { CollectedAtUtc = previous.CollectedAtUtc.AddMinutes(1), Provenance = "later" };
		ObservationDto[] points = [current, baseline, previous, previous, laterCollection];
		VisitsAccelerationEvidenceDto result = Build(points, current, baseline);
		VisitsAccelerationEvidenceDto reverse = Build(points.Reverse().ToArray(), current, baseline);
		Assert.Equal(JsonSerializer.Serialize(result), JsonSerializer.Serialize(reverse));
		Assert.Equal(laterCollection, result.PreviousBaseline);
		Assert.NotNull(result.VelocityChangePerDay);
	}

	[Fact]
	public void DuplicateValuesWithDifferentAdapterVersionsAreNotSilentlyMerged()
	{
		ObservationDto previous = Visits(0m, s_anchor.AddDays(-14));
		VisitsAccelerationEvidenceDto result = Build([previous, previous with { AdapterVersion = "v2" }],
			Visits(300m, s_anchor), Visits(140m, s_anchor.AddDays(-7)));
		Assert.Null(result.VelocityChangePerDay);
		Assert.Contains("acceleration_incompatible_adapter_version", result.Limitations);
	}

	[Fact]
	public void LegacyTemporalEvidenceWithoutAccelerationStillDeserializes()
	{
		const string json = """
			{"comparisonAtUtc":"2026-10-18T12:00:00Z","ccu":null,"visitsCurrent":null,"visitsBaseline":null,
			 "visitsElapsedSeconds":null,"baselineOffsetSeconds":null,"visitsVelocityPerDay":null,"isApproximateVisitsWindow":null}
			""";
		GameTemporalEvidenceDto restored = JsonSerializer.Deserialize<GameTemporalEvidenceDto>(json,
			new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
		Assert.Null(restored.Acceleration);
		Assert.Equal(s_anchor, restored.ComparisonAtUtc);
	}

	[Fact]
	public void EvidenceRoundTripPreservesActualThirdObservationAndDecimalVelocity()
	{
		ObservationDto current = Visits(300m, s_anchor);
		ObservationDto baseline = Visits(140m, s_anchor.AddDays(-7));
		VisitsAccelerationEvidenceDto evidence = Build([Visits(0m, s_anchor.AddDays(-14).AddTicks(1))], current, baseline);
		string json = JsonSerializer.Serialize(evidence);
		VisitsAccelerationEvidenceDto restored = JsonSerializer.Deserialize<VisitsAccelerationEvidenceDto>(json)!;
		Assert.Equal(evidence.PreviousBaseline, restored.PreviousBaseline);
		Assert.Equal(evidence.PreviousVelocityPerDay, restored.PreviousVelocityPerDay);
		Assert.Equal(evidence.VelocityChangePerDay, restored.VelocityChangePerDay);
		Assert.Equal(0.0000001m, restored.PreviousBaselineOffsetSeconds);
	}

	private static VisitsAccelerationEvidenceDto Build(IReadOnlyList<ObservationDto> points, ObservationDto? current,
		ObservationDto? baseline) => VisitsAccelerationBuilder.Build(points, current, baseline, s_anchor, s_anchor);

	private static ObservationDto Visits(decimal value, DateTime observedAtUtc) => new("roblox", "1", "game", "visits", value,
		"count", observedAtUtc, observedAtUtc, observedAtUtc, observedAtUtc, null, null, "observed", "test_provenance", "roblox-v1");
}
