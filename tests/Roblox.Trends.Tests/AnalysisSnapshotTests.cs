using System.Globalization;
using System.Text.Json;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class AnalysisSnapshotTests
{
	private static readonly DateTime s_capturedAtUtc = new(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void SnapshotUsesLatestActualCcuAndExplainsMissingScores()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100m, s_capturedAtUtc.AddMinutes(-10)),
			Observation(1, "ccu", 250m, s_capturedAtUtc.AddMinutes(-1))
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		GameListItemDto game = snapshot.Games.Single(game => game.UniverseId == 1);

		Assert.Equal(250, game.CcuNow);
		Assert.Null(game.VisitsDelta7d);
		Assert.Null(game.PopularityScore);
		Assert.Null(game.GrowthScore);
		Assert.Null(game.OpportunityScore);
		Assert.Equal("insufficient_history", game.Phase);
		Assert.Equal("low", game.Confidence);
		Assert.Contains("youtube_activity", snapshot.Explanation!.Games[0].MissingComponents["popularity"]);
		Assert.Contains("v7_pilot_not_representatively_calibrated", snapshot.Explanation.Limitations);
		Assert.Contains("insufficient_comparison:ccu", snapshot.Explanation.Games[0].Limitations);
	}

	[Theory]
	[InlineData(6)]
	[InlineData(7)]
	[InlineData(8)]
	public void VisitsDeltaRequiresBaselineWithinSevenDayTolerance(int days)
	{
		DateTime currentUtc = s_capturedAtUtc.AddMinutes(-1);
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 100m, currentUtc.AddDays(-days)),
			Observation(1, "visits", 125m, currentUtc)
		]);

		GameListItemDto game = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input).Games[0];

		Assert.Equal(days == 7 ? 25m : null, game.VisitsDelta7d);
	}

	[Fact]
	public void VisitsDoesNotPairDifferentGeographicScopes()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)) with { Region = "US" },
			Observation(1, "visits", 125m, s_capturedAtUtc) with { Region = "GB" }
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].VisitsDelta7d);
		Assert.Contains("baseline_scope_mismatch:visits", snapshot.Explanation!.Games[0].Limitations);
	}

	[Fact]
	public void SnapshotNormalizesOnlyComparableGamesAndPreservesMissingComponents()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100m, s_capturedAtUtc), Observation(2, "ccu", 200m, s_capturedAtUtc),
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)), Observation(1, "visits", 110m, s_capturedAtUtc),
			Observation(2, "visits", 100m, s_capturedAtUtc.AddDays(-7)), Observation(2, "visits", 200m, s_capturedAtUtc)
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(0m, snapshot.Explanation!.Games[0].NormalizedComponents["ccu"]);
		Assert.Equal(1m, snapshot.Explanation.Games[1].NormalizedComponents["ccu"]);
		Assert.Equal(0m, snapshot.Explanation.Games[0].NormalizedComponents["visits_delta_7d"]);
		Assert.Equal(1m, snapshot.Explanation.Games[1].NormalizedComponents["visits_velocity_7d"]);
		Assert.All(snapshot.Games, game => Assert.Null(game.PopularityScore));
		Assert.Contains("acceleration", snapshot.Explanation.Games[1].MissingComponents["growth"]);
	}

	[Theory]
	[InlineData("region")]
	[InlineData("language")]
	[InlineData("unit")]
	[InlineData("source")]
	public void SnapshotNeverCombinesIncomparableCcuScales(string difference)
	{
		ObservationDto second = Observation(2, "ccu", 200m, s_capturedAtUtc);
		second = difference switch
		{
			"region" => second with { Region = "US" },
			"language" => second with { Language = "en" },
			"unit" => second with { UnitScale = "count" },
			_ => second with { SourceId = "youtube" }
		};
		AnalysisInput input = CreateInput([Observation(1, "ccu", 100m, s_capturedAtUtc), second]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.All(snapshot.Explanation!.Games, game => Assert.Null(game.NormalizedComponents["ccu"]));
	}

	[Fact]
	public void SnapshotRejectsConflictingCountsInsteadOfChoosingOne()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100m, s_capturedAtUtc), Observation(1, "ccu", 200m, s_capturedAtUtc)
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].CcuNow);
		Assert.Contains("conflicting_measurements:ccu", snapshot.Explanation!.Games[0].Limitations);
	}

	[Fact]
	public void SnapshotExcludesFractionalFutureAndUnselectedMeasurements()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100.5m, s_capturedAtUtc),
			Observation(1, "ccu", 200m, s_capturedAtUtc.AddSeconds(1)),
			Observation(1, "ccu", 300m, s_capturedAtUtc) with { Region = "US" }
		]);
		input = input with { Request = input.Request with { Regions = ["GB"] } };

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].CcuNow);
	}

	[Fact]
	public void SnapshotReproducesIdenticalOutputWhenInputOrderChanges()
	{
		Guid snapshotId = Guid.NewGuid();
		AnalysisInput input = CreateInput([
			Observation(2, "ccu", 200m, s_capturedAtUtc), Observation(1, "ccu", 100m, s_capturedAtUtc),
			Observation(1, "ccu", 50m, s_capturedAtUtc.AddHours(-1))
		]);
		AnalysisInput reordered = input with { Games = input.Games.Reverse().ToArray(), Observations = input.Observations.Reverse().ToArray() };

		string first = JsonSerializer.Serialize(AnalysisSnapshotBuilder.Build(snapshotId, input));
		string second = JsonSerializer.Serialize(AnalysisSnapshotBuilder.Build(snapshotId, reordered));

		Assert.Equal(first, second);
	}

	[Theory]
	[InlineData(900, true)]
	[InlineData(901, false)]
	public void CurrentFreshnessBoundaryIsInclusive(int ageSeconds, bool available)
	{
		ObservationDto point = Observation(1, "ccu", 250m, s_capturedAtUtc.AddSeconds(-ageSeconds));
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), CreateInput([point]));

		Assert.Equal(available ? 250 : null, snapshot.Games[0].CcuNow);
		Assert.Equal(available ? point : null, snapshot.Explanation!.Games[0].TemporalEvidence!.Ccu);
		if (available == false)
		{
			Assert.Contains("current_measurement_stale:ccu", snapshot.Explanation.Games[0].Limitations);
		}
	}

	[Fact]
	public void CurrentMustBelongToOriginalPeriodEvenWhenFresh()
	{
		AnalysisInput input = CreateInput([Observation(1, "ccu", 200m, s_capturedAtUtc.AddMinutes(-2))]) with
		{
			PeriodStartUtc = s_capturedAtUtc.AddMinutes(-1)
		};

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].CcuNow);
	}

	[Fact]
	public void FreshnessUsesPeriodEndRatherThanCaptureTime()
	{
		DateTime periodEnd = s_capturedAtUtc.AddHours(-1);
		AnalysisInput input = CreateInput([Observation(1, "ccu", 200m, periodEnd)]) with { PeriodEndUtc = periodEnd };

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(200, snapshot.Games[0].CcuNow);
		Assert.Equal(periodEnd, snapshot.Explanation!.Games[0].TemporalEvidence!.ComparisonAtUtc);
	}

	[Fact]
	public void StaleDifferentScopeDoesNotMakeFreshMeasurementAmbiguous()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100m, s_capturedAtUtc.AddMinutes(-16)) with { Region = "US" },
			Observation(1, "ccu", 200m, s_capturedAtUtc) with { Region = "GB" }
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(200, snapshot.Games[0].CcuNow);
		Assert.DoesNotContain("ambiguous_measurement_scope:ccu", snapshot.Explanation!.Games[0].Limitations);
	}

	[Theory]
	[InlineData("region")]
	[InlineData("language")]
	public void MultipleFreshScopesRemainAmbiguous(string difference)
	{
		ObservationDto second = Observation(1, "ccu", 200m, s_capturedAtUtc);
		second = difference == "region" ? second with { Region = "US" } : second with { Language = "en" };
		AnalysisInput input = CreateInput([Observation(1, "ccu", 100m, s_capturedAtUtc.AddMinutes(-1)), second]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].CcuNow);
		Assert.Contains("ambiguous_measurement_scope:ccu", snapshot.Explanation!.Games[0].Limitations);
	}

	[Fact]
	public void AsynchronousFreshSamplesShareOneSnapshotComparisonWindow()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100m, s_capturedAtUtc.AddMinutes(-15)),
			Observation(2, "ccu", 200m, s_capturedAtUtc.AddSeconds(-1))
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(0m, snapshot.Explanation!.Games[0].NormalizedComponents["ccu"]);
		Assert.Equal(1m, snapshot.Explanation.Games[1].NormalizedComponents["ccu"]);
		Assert.All(snapshot.Explanation.Games, game => Assert.Equal(s_capturedAtUtc, game.TemporalEvidence!.ComparisonAtUtc));
	}

	[Theory]
	[InlineData(-900, true)]
	[InlineData(900, true)]
	[InlineData(-901, false)]
	[InlineData(901, false)]
	public void BaselineToleranceBoundaryIsInclusiveAndEvidencePreservesActualTimes(int offsetSeconds, bool available)
	{
		DateTime currentUtc = s_capturedAtUtc.AddMinutes(-1);
		ObservationDto current = Observation(1, "visits", 125m, currentUtc);
		ObservationDto baseline = Observation(1, "visits", 100m, currentUtc.AddDays(-7).AddSeconds(offsetSeconds));
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), CreateInput([current, baseline]));
		GameTemporalEvidenceDto evidence = snapshot.Explanation!.Games[0].TemporalEvidence!;

		Assert.Equal(available ? 25m : null, snapshot.Games[0].VisitsDelta7d);
		Assert.Equal(current, evidence.VisitsCurrent);
		Assert.Equal(available ? baseline : null, evidence.VisitsBaseline);
		if (available)
		{
			Assert.Equal((decimal)(currentUtc - baseline.ObservedAtUtc).TotalSeconds, evidence.VisitsElapsedSeconds);
			Assert.Equal((decimal)offsetSeconds, evidence.BaselineOffsetSeconds);
			Assert.Equal(true, evidence.IsApproximateVisitsWindow);
		}
		else
		{
			Assert.Null(evidence.VisitsElapsedSeconds);
			Assert.Null(evidence.VisitsVelocityPerDay);
			Assert.Contains("visits_baseline_missing", snapshot.Explanation.Games[0].Limitations);
		}
	}

	[Fact]
	public void BaselineNearestToCurrentMinusSevenDaysWinsAndTieChoosesEarlier()
	{
		DateTime target = s_capturedAtUtc.AddDays(-7);
		ObservationDto earlier = Observation(1, "visits", 100m, target.AddMinutes(-5));
		ObservationDto later = Observation(1, "visits", 110m, target.AddMinutes(5));
		ObservationDto distant = Observation(1, "visits", 90m, target.AddMinutes(-10));
		AnalysisInput input = CreateInput([later, Observation(1, "visits", 150m, s_capturedAtUtc), distant, earlier]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(50m, snapshot.Games[0].VisitsDelta7d);
		Assert.Equal(earlier, snapshot.Explanation!.Games[0].TemporalEvidence!.VisitsBaseline);
		Assert.Equal(-300m, snapshot.Explanation.Games[0].TemporalEvidence!.BaselineOffsetSeconds);
	}

	[Fact]
	public void SevenDayPeriodUsesSupportBaselineBeforeItsStartWithoutInterpolating()
	{
		DateTime currentUtc = s_capturedAtUtc.AddMinutes(-10);
		ObservationDto baseline = Observation(1, "visits", 100m, currentUtc.AddDays(-7).AddMinutes(-5));
		AnalysisInput input = CreateInput([baseline, Observation(1, "visits", 150m, currentUtc)]);
		input = input with { Request = input.Request with { PeriodPreset = "7d" }, PeriodStartUtc = s_capturedAtUtc.AddDays(-7) };

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(input.PeriodStartUtc, snapshot.PeriodStartUtc);
		Assert.Equal(50m, snapshot.Games[0].VisitsDelta7d);
		Assert.Equal(baseline, snapshot.Explanation!.Games[0].TemporalEvidence!.VisitsBaseline);
		Assert.True(baseline.ObservedAtUtc < snapshot.PeriodStartUtc);
	}

	[Fact]
	public void ExactPairEvidenceMarksWindowAsExact()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)),
			Observation(1, "visits", 240m, s_capturedAtUtc)
		]);

		GameTemporalEvidenceDto evidence = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input).Explanation!.Games[0].TemporalEvidence!;

		Assert.Equal(604800m, evidence.VisitsElapsedSeconds);
		Assert.Equal(0m, evidence.BaselineOffsetSeconds);
		Assert.Equal(20m, evidence.VisitsVelocityPerDay);
		Assert.Equal(false, evidence.IsApproximateVisitsWindow);
	}

	[Theory]
	[InlineData("region")]
	[InlineData("language")]
	public void BaselineMustMatchCurrentScopeEvenWhenCloserCandidateExists(string difference)
	{
		ObservationDto wrongScope = Observation(1, "visits", 110m, s_capturedAtUtc.AddDays(-7));
		wrongScope = difference == "region" ? wrongScope with { Region = "US" } : wrongScope with { Language = "en" };
		ObservationDto matching = Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7).AddMinutes(-1));
		AnalysisInput input = CreateInput([wrongScope, matching, Observation(1, "visits", 150m, s_capturedAtUtc)]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(50m, snapshot.Games[0].VisitsDelta7d);
		Assert.Equal(matching, snapshot.Explanation!.Games[0].TemporalEvidence!.VisitsBaseline);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CounterDecreaseInvalidatesGrowthEvenIfItRecoversBeforeCurrent(bool recovered)
	{
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)),
			Observation(1, "visits", 50m, s_capturedAtUtc.AddDays(-3)),
			Observation(1, "visits", recovered ? 150m : 75m, s_capturedAtUtc)
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].VisitsDelta7d);
		Assert.Null(snapshot.Explanation!.Games[0].TemporalEvidence!.VisitsVelocityPerDay);
		Assert.Contains("visits_counter_decreased", snapshot.Explanation.Games[0].Limitations);
	}

	[Theory]
	[InlineData(-7)]
	[InlineData(-3)]
	[InlineData(0)]
	public void ConflictingCountsAnywhereInSelectedIntervalInvalidateGrowth(int daysBeforeCurrent)
	{
		DateTime conflictingUtc = s_capturedAtUtc.AddDays(daysBeforeCurrent);
		decimal expectedValue = daysBeforeCurrent == -7 ? 100m : daysBeforeCurrent == 0 ? 200m : 150m;
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)),
			Observation(1, "visits", expectedValue, conflictingUtc),
			Observation(1, "visits", expectedValue + 1m, conflictingUtc),
			Observation(1, "visits", 200m, s_capturedAtUtc)
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Null(snapshot.Games[0].VisitsDelta7d);
		Assert.Null(snapshot.Explanation!.Games[0].TemporalEvidence!.VisitsVelocityPerDay);
		Assert.Contains("conflicting_measurements:visits", snapshot.Explanation.Games[0].Limitations);
	}

	[Fact]
	public void ResetOutsideSelectedIntervalOrInAnotherScopeDoesNotInvalidateGrowth()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 10000m, s_capturedAtUtc.AddDays(-8)),
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)),
			Observation(1, "visits", 0m, s_capturedAtUtc.AddDays(-3)) with { Region = "US" },
			Observation(1, "visits", 200m, s_capturedAtUtc)
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);

		Assert.Equal(100m, snapshot.Games[0].VisitsDelta7d);
		Assert.DoesNotContain("visits_counter_decreased", snapshot.Explanation!.Games[0].Limitations);
	}

	[Fact]
	public void VelocityUsesActualElapsedDaysAndNormalizesIndependentlyOfDelta()
	{
		ObservationDto firstBaseline = Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7).AddMinutes(-15));
		ObservationDto secondBaseline = Observation(2, "visits", 100m, s_capturedAtUtc.AddDays(-7).AddMinutes(15));
		AnalysisInput input = CreateInput([
			firstBaseline, Observation(1, "visits", 1100m, s_capturedAtUtc),
			secondBaseline, Observation(2, "visits", 1099m, s_capturedAtUtc)
		]);

		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		GameScoreExplanationDto first = snapshot.Explanation!.Games[0];
		GameScoreExplanationDto second = snapshot.Explanation.Games[1];

		Assert.Equal(1m, first.NormalizedComponents["visits_delta_7d"]);
		Assert.Equal(0m, second.NormalizedComponents["visits_delta_7d"]);
		Assert.Equal(0m, first.NormalizedComponents["visits_velocity_7d"]);
		Assert.Equal(1m, second.NormalizedComponents["visits_velocity_7d"]);
		Assert.Equal(1000m * 86400m / 605700m, first.TemporalEvidence!.VisitsVelocityPerDay!.Value, 12);
		Assert.Equal(999m * 86400m / 603900m, second.TemporalEvidence!.VisitsVelocityPerDay!.Value, 12);
	}

	[Fact]
	public void TemporalEvidenceAndPolicySurviveJsonRoundTrip()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "ccu", 100m, s_capturedAtUtc.AddMinutes(-1)),
			Observation(1, "visits", 100m, s_capturedAtUtc.AddDays(-7)),
			Observation(1, "visits", 240m, s_capturedAtUtc)
		]);
		AnalysisSnapshotDto original = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		AnalysisSnapshotDto restored = JsonSerializer.Deserialize<AnalysisSnapshotDto>(JsonSerializer.Serialize(original, options), options)!;

		Assert.Equal("v7-product-pilot", restored.AlgorithmVersion);
		Assert.Equal(900, restored.Explanation!.TemporalPolicy!.MaximumCurrentAgeSeconds);
		Assert.Equal(900, restored.Explanation.TemporalPolicy.BaselineToleranceSeconds);
		Assert.Equal(604800, restored.Explanation.TemporalPolicy.VisitsWindowSeconds);
		Assert.Equal(1209600, restored.Explanation.TemporalPolicy.AccelerationWindowSeconds);
		Assert.Equal("count_per_day_difference", restored.Explanation.TemporalPolicy.AccelerationUnit);
		Assert.Equal(1800, restored.Explanation.TemporalPolicy.PreviousIntervalMaximumDeviationSeconds);
		Assert.Equal(JsonSerializer.Serialize(original.Explanation!.Games[0].TemporalEvidence, options),
			JsonSerializer.Serialize(restored.Explanation.Games[0].TemporalEvidence, options));
	}

	[Fact]
	public void ExistingSnapshotJsonWithoutTemporalFieldsRemainsReadable()
	{
		const string json = """
			{
			  "snapshotId":"11111111-1111-1111-1111-111111111111", "algorithmVersion":"v1-minmax",
			  "createdAtUtc":"2026-10-17T12:00:00Z", "periodStartUtc":"2026-10-10T12:00:00Z",
			  "periodEndUtc":"2026-10-17T12:00:00Z", "games":[],
			  "explanation":{"normalization":"min_max_0_1_per_comparable_cohort","comparisonDimensions":[],
			    "limitations":[],"games":[{"universeId":1,"normalizedComponents":{},"missingComponents":{},"limitations":[]}]}
			}
			""";

		AnalysisSnapshotDto snapshot = JsonSerializer.Deserialize<AnalysisSnapshotDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

		Assert.Equal("v1-minmax", snapshot.AlgorithmVersion);
		Assert.Null(snapshot.Explanation!.TemporalPolicy);
		Assert.Null(snapshot.Explanation.Games[0].TemporalEvidence);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task HandlerPreservesInputProvenanceExpiryAndLeaseFence(bool storeResult)
	{
		AnalysisInput input = CreateInput([Observation(1, "ccu", 100m, s_capturedAtUtc)]);
		var reader = new InputReader(input);
		var store = new SnapshotStore(storeResult);
		var handler = new AnalysisJobHandler(reader, store, new FixedTimeProvider(s_capturedAtUtc));
		Guid jobId = Guid.NewGuid();
		Guid token = Guid.NewGuid();
		var lease = new JobLease(jobId, "analysis", JsonSerializer.Serialize(input.Request, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
			null, token, s_capturedAtUtc.AddMinutes(1), 1, null);

		bool completed = await handler.ExecuteAsync(lease, CancellationToken.None);

		Assert.Equal(storeResult, completed);
		Assert.Equal(jobId, store.Snapshot!.SnapshotId);
		Assert.Equal(jobId, store.JobId);
		Assert.Equal(token, store.LeaseToken);
		Assert.Equal(input.EarliestExpiryUtc, store.InputsExpireAtUtc);
		using JsonDocument captured = JsonDocument.Parse(store.InputsJson!);
		Assert.Equal("v7-product-pilot", captured.RootElement.GetProperty("algorithmVersion").GetString());
		Assert.Equal("not_validated", captured.RootElement.GetProperty("parameters").GetProperty("productPolicy").GetProperty("calibrationStatus").GetString());
		Assert.Equal("test-provenance", captured.RootElement.GetProperty("input").GetProperty("observations")[0].GetProperty("provenance").GetString());
		Assert.Equal("null_without_weight_redistribution", captured.RootElement.GetProperty("parameters").GetProperty("missingComponents").GetString());
		JsonElement externalPolicy = captured.RootElement.GetProperty("parameters").GetProperty("externalInterestPolicy");
		Assert.Equal(0.50m, externalPolicy.GetProperty("youTubeActivityWeight").GetDecimal());
		Assert.Equal(0.50m, externalPolicy.GetProperty("searchInterestWeight").GetDecimal());
		Assert.Equal(externalPolicy.GetRawText(), captured.RootElement.GetProperty("explanation").GetProperty("externalInterestPolicy").GetRawText());
	}

	[Fact]
	public async Task HandlerRefusesInputsThatExpiredDuringCalculation()
	{
		AnalysisInput input = CreateInput([]) with { EarliestExpiryUtc = s_capturedAtUtc };
		var store = new SnapshotStore(true);
		var handler = new AnalysisJobHandler(new InputReader(input), store, new FixedTimeProvider(s_capturedAtUtc));
		var lease = new JobLease(Guid.NewGuid(), "analysis", JsonSerializer.Serialize(input.Request), null,
			Guid.NewGuid(), s_capturedAtUtc.AddMinutes(1), 1, null);

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.ExecuteAsync(lease, CancellationToken.None));

		Assert.Equal("analysis_inputs_expired", error.Message);
		Assert.Null(store.Snapshot);
	}

	[Fact]
	public void AccelerationNormalizesNegativeZeroAndPositiveChangesWithoutCompletingMissingScores()
	{
		AnalysisInput input = CreateInput([]);
		input = input with
		{
			Games = input.Games.Concat([input.Games[0] with { UniverseId = 3, Name = "Third" }]).ToArray(),
			Observations = new decimal[] { 1050m, 1400m, 2100m }.SelectMany((current, index) => new[]
			{
				Observation(index + 1, "visits", 0m, s_capturedAtUtc.AddDays(-14)),
				Observation(index + 1, "visits", 700m, s_capturedAtUtc.AddDays(-7)),
				Observation(index + 1, "visits", current, s_capturedAtUtc)
			}).ToArray()
		};
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		GameScoreExplanationDto[] explanations = snapshot.Explanation!.Games.ToArray();
		Assert.Equal(new decimal?[] { -50m, 0m, 100m }, explanations.Select(item => item.TemporalEvidence!.Acceleration!.VelocityChangePerDay));
		Assert.Equal(new decimal?[] { 0m, 50m / 150m, 1m }, explanations.Select(item => item.NormalizedComponents["acceleration"]));
		Assert.All(explanations, item => Assert.DoesNotContain("acceleration", item.MissingComponents["growth"]));
		Assert.All(snapshot.Games, game => Assert.Null(game.GrowthScore));
	}

	[Fact]
	public void InvalidPreviousWeekDoesNotEraseValidLatestWeekVisits()
	{
		AnalysisInput input = CreateInput([
			Observation(1, "visits", 1000m, s_capturedAtUtc.AddDays(-14)),
			Observation(1, "visits", 500m, s_capturedAtUtc.AddDays(-10)),
			Observation(1, "visits", 700m, s_capturedAtUtc.AddDays(-7)),
			Observation(1, "visits", 1400m, s_capturedAtUtc)
		]);
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(Guid.NewGuid(), input);
		GameTemporalEvidenceDto evidence = snapshot.Explanation!.Games[0].TemporalEvidence!;
		Assert.Equal(700m, snapshot.Games[0].VisitsDelta7d);
		Assert.Equal(100m, evidence.VisitsVelocityPerDay);
		Assert.Null(evidence.Acceleration!.VelocityChangePerDay);
		Assert.Null(snapshot.Explanation.Games[0].NormalizedComponents["acceleration"]);
		Assert.NotEmpty(evidence.Acceleration.Limitations);
	}

	private static AnalysisInput CreateInput(IReadOnlyList<ObservationDto> observations)
	{
		var request = new AnalysisJobRequestDto("14d", ["roblox"], [], [], new AnalysisFilterDto([], null, null), "normal");
		GameListItemDto[] games = [
			new(1, "First", "Creator", null, null, null, null, null, null, null, "insufficient_history", "low"),
			new(2, "Second", "Creator", null, null, null, null, null, null, null, "insufficient_history", "low")
		];
		return new AnalysisInput(request, s_capturedAtUtc, s_capturedAtUtc.AddDays(-14), s_capturedAtUtc,
			s_capturedAtUtc.AddDays(1), games, observations);
	}

	private static ObservationDto Observation(long universeId, string metric, decimal value, DateTime observedAtUtc)
	{
		return new ObservationDto("roblox", universeId.ToString(CultureInfo.InvariantCulture), "game", metric, value,
			metric == "ccu" ? "concurrent_players" : "count", observedAtUtc, observedAtUtc, observedAtUtc,
			observedAtUtc, null, null, "observed", "test-provenance", "test-v1");
	}

	private sealed class FixedTimeProvider(DateTime utc) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(utc);
	}

	private sealed class InputReader(AnalysisInput input) : IAnalysisInputReader
	{
		public Task<AnalysisInput> ReadAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken) => Task.FromResult(input);
	}

	private sealed class SnapshotStore(bool result) : ISnapshotStore
	{
		public Guid JobId { get; private set; }
		public Guid LeaseToken { get; private set; }
		public AnalysisSnapshotDto? Snapshot { get; private set; }
		public DateTime InputsExpireAtUtc { get; private set; }
		public string? InputsJson { get; private set; }

		public Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken) => Task.FromResult(Snapshot);

		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto snapshot, DateTime inputsExpireAtUtc,
			string inputsJson, CancellationToken cancellationToken)
		{
			JobId = jobId;
			LeaseToken = leaseToken;
			Snapshot = snapshot;
			InputsExpireAtUtc = inputsExpireAtUtc;
			InputsJson = inputsJson;
			return Task.FromResult(result);
		}
	}
}
