using System.Globalization;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;

namespace Roblox.Trends.Infrastructure.Analysis;

public static class AnalysisSnapshotBuilder
{
	public static AnalysisSnapshotDto Build(Guid snapshotId, AnalysisInput input)
	{
		ArgumentNullException.ThrowIfNull(input);
		if (input.CapturedAtUtc.Kind != DateTimeKind.Utc || input.PeriodStartUtc.Kind != DateTimeKind.Utc
			|| input.PeriodEndUtc.Kind != DateTimeKind.Utc || input.PeriodStartUtc > input.PeriodEndUtc
			|| input.PeriodEndUtc > input.CapturedAtUtc)
		{
			throw new ArgumentException("Analysis input must have ordered UTC boundaries.", nameof(input));
		}

		DateTime observationStartUtc = AnalysisTemporalPolicy.GetObservationStartUtc(input.PeriodStartUtc, input.PeriodEndUtc);
		var observations = input.Observations.Where(observation => IsEligible(observation, input, observationStartUtc))
			.Select(observation => (UniverseId: ParseUniverseId(observation.ExternalEntityId), Observation: observation))
			.Where(item => item.UniverseId > 0).ToLookup(item => item.UniverseId, item => item.Observation);
		var ccuSamples = new List<MetricSample>();
		var deltaSamples = new List<MetricSample>();
		var velocitySamples = new List<MetricSample>();
		var accelerationSamples = new List<MetricSample>();
		IReadOnlyDictionary<long, YouTubeIndicatorsDto> youtubeByGame = YouTubeIndicatorBuilder.Build(input);
		var activitySamples = new List<MetricSample>();
		var breadthSamples = new List<MetricSample>();
		var publicationSamples = new List<MetricSample>();
		var creatorGrowthSamples = new List<MetricSample>();
		IReadOnlyDictionary<long, GoogleTrendsSearchEvidenceDto> searchByGame = GoogleTrendsSearchBuilder.Build(input);
		var searchInterestSamples = new List<MetricSample>();
		var searchDeltaSamples = new List<MetricSample>();
		var ccuByGame = new Dictionary<long, int?>();
		var deltaByGame = new Dictionary<long, decimal?>();
		var evidenceByGame = new Dictionary<long, GameTemporalEvidenceDto>();
		var limitationsByGame = new Dictionary<long, List<string>>();

		foreach (GameListItemDto game in input.Games.OrderBy(game => game.UniverseId))
		{
			var limitations = new List<string>();
			limitationsByGame.Add(game.UniverseId, limitations);
			GoogleTrendsSearchEvidenceDto search = searchByGame[game.UniverseId];
			limitations.AddRange(search.Limitations);
			AddSearchSample(searchInterestSamples, game.UniverseId, "search_interest", search.InterestMean7d, search);
			AddSearchSample(searchDeltaSamples, game.UniverseId, "search_delta", search.Delta, search);
			YouTubeIndicatorsDto youtube = youtubeByGame[game.UniverseId];
			limitations.AddRange(youtube.Limitations);
			AddYouTubeSample(activitySamples, game.UniverseId, "youtube_activity", youtube.ActivityViewsPerDay, "count_per_day");
			AddYouTubeSample(breadthSamples, game.UniverseId, "influencer_breadth", youtube.DistinctChannels7d, "count");
			AddYouTubeSample(publicationSamples, game.UniverseId, "new_content_count", youtube.NewContentCount7d, "count");
			AddYouTubeSample(creatorGrowthSamples, game.UniverseId, "creator_breadth_growth", youtube.CreatorBreadthGrowth7d, "count");
			ObservationDto[] points = observations[game.UniverseId].ToArray();
			ObservationDto? ccu = SelectCurrent(points, "ccu", "concurrent_players", input, limitations);
			if (ccu?.Value > int.MaxValue)
			{
				limitations.Add("ccu_out_of_range");
				ccu = null;
			}
			ccuByGame.Add(game.UniverseId, ccu is null ? null : (int)ccu.Value);
			if (ccu is not null)
			{
				ccuSamples.Add(Sample(ccu, game.UniverseId, "ccu", ccu.Value, ccu.UnitScale));
			}

			ObservationDto? currentVisits = SelectCurrent(points, "visits", "count", input, limitations);
			ObservationDto? baseline = currentVisits is null ? null : SelectBaseline(points, currentVisits, limitations);
			decimal? delta = null;
			decimal? elapsedSeconds = null;
			decimal? baselineOffsetSeconds = null;
			decimal? velocityPerDay = null;
			if (currentVisits is not null && baseline is not null)
			{
				long elapsedTicks = (currentVisits.ObservedAtUtc - baseline.ObservedAtUtc).Ticks;
				elapsedSeconds = elapsedTicks / (decimal)TimeSpan.TicksPerSecond;
				baselineOffsetSeconds = (baseline.ObservedAtUtc - (currentVisits.ObservedAtUtc - AnalysisTemporalPolicy.VisitsWindow)).Ticks
					/ (decimal)TimeSpan.TicksPerSecond;
				if (HasConsistentVisitsHistory(points, baseline, currentVisits, limitations))
				{
					decimal visitsDelta = currentVisits.Value - baseline.Value;
					decimal visitsVelocityPerDay = visitsDelta / (elapsedTicks / (decimal)TimeSpan.TicksPerDay);
					delta = visitsDelta;
					velocityPerDay = visitsVelocityPerDay;
					deltaSamples.Add(Sample(currentVisits, game.UniverseId, "visits_delta_7d", visitsDelta, "count"));
					velocitySamples.Add(Sample(currentVisits, game.UniverseId, "visits_velocity_7d", visitsVelocityPerDay, "count_per_day"));
					if (baselineOffsetSeconds != 0m)
					{
						limitations.Add("approximate_7d_visits_window");
					}
				}
			}
			else
			{
				limitations.Add("visits_baseline_missing");
			}
			deltaByGame.Add(game.UniverseId, delta);
			VisitsAccelerationEvidenceDto acceleration = VisitsAccelerationBuilder.Build(points, currentVisits, baseline,
				input.PeriodEndUtc, input.CapturedAtUtc);
			limitations.AddRange(acceleration.Limitations);
			if (acceleration.VelocityChangePerDay.HasValue)
			{
				accelerationSamples.Add(Sample(currentVisits!, game.UniverseId, "acceleration",
					acceleration.VelocityChangePerDay.Value, "count_per_day_difference"));
			}
			evidenceByGame.Add(game.UniverseId, new GameTemporalEvidenceDto(input.PeriodEndUtc, ccu, currentVisits, baseline,
				elapsedSeconds, baselineOffsetSeconds, velocityPerDay, baselineOffsetSeconds.HasValue ? baselineOffsetSeconds != 0m : null,
				acceleration));
		}

		IReadOnlyDictionary<long, decimal?> normalizedCcu = Normalize(ccuSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedDelta = Normalize(deltaSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedVelocity = Normalize(velocitySamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedAcceleration = Normalize(accelerationSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedActivity = Normalize(activitySamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedBreadth = Normalize(breadthSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedPublications = Normalize(publicationSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedCreatorGrowth = Normalize(creatorGrowthSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedSearchInterest = Normalize(searchInterestSamples, limitationsByGame);
		IReadOnlyDictionary<long, decimal?> normalizedSearchDelta = Normalize(searchDeltaSamples, limitationsByGame);
		IReadOnlyDictionary<long, ProductEvidenceBuilder.ProductContext> productContexts = ProductEvidenceBuilder.BuildContexts(input, ccuByGame);
		var games = new List<GameListItemDto>();
		var explanations = new List<GameScoreExplanationDto>();
		foreach (GameListItemDto game in input.Games.OrderBy(game => game.UniverseId))
		{
			decimal? ccu = normalizedCcu.GetValueOrDefault(game.UniverseId);
			decimal? delta = normalizedDelta.GetValueOrDefault(game.UniverseId);
			decimal? velocity = normalizedVelocity.GetValueOrDefault(game.UniverseId);
			decimal? acceleration = normalizedAcceleration.GetValueOrDefault(game.UniverseId);
			decimal? activity = normalizedActivity.GetValueOrDefault(game.UniverseId);
			decimal? breadth = normalizedBreadth.GetValueOrDefault(game.UniverseId);
			decimal? publications = normalizedPublications.GetValueOrDefault(game.UniverseId);
			decimal? creatorGrowth = normalizedCreatorGrowth.GetValueOrDefault(game.UniverseId);
			decimal? searchInterest = normalizedSearchInterest.GetValueOrDefault(game.UniverseId);
			decimal? searchDelta = normalizedSearchDelta.GetValueOrDefault(game.UniverseId);
			ScoreResult popularity = TrendScoreCalculator.CalculatePopularity(ccu, velocity, activity, searchInterest, breadth);
			ScoreResult growth = TrendScoreCalculator.CalculateGrowth(delta, acceleration, publications, creatorGrowth, searchDelta);
			ScoreResult externalInterest = TrendScoreCalculator.CalculateExternalInterest(activity, searchInterest);
			ProductEvidenceBuilder.ProductEvaluation product = ProductEvidenceBuilder.Evaluate(input, productContexts[game.UniverseId],
				evidenceByGame[game.UniverseId], youtubeByGame[game.UniverseId], searchByGame[game.UniverseId],
				[ccu, velocity, activity, searchInterest, breadth, delta, acceleration, publications, creatorGrowth, searchDelta],
				growth.Value, popularity.Value, limitationsByGame[game.UniverseId]);
			ScoreResult opportunity = TrendScoreCalculator.CalculateOpportunity(growth.Value, externalInterest.Value,
				product.Competition, product.Freshness, product.Confidence.Score);
			games.Add(game with
			{
				CcuNow = ccuByGame[game.UniverseId], VisitsDelta7d = deltaByGame[game.UniverseId],
				PopularityScore = popularity.Value, GrowthScore = growth.Value, OpportunityScore = opportunity.Value,
				Phase = product.Phase.Phase, Confidence = product.Confidence.Label
			});
			var components = new SortedDictionary<string, decimal?>(StringComparer.Ordinal)
			{
				["ccu"] = ccu, ["visits_velocity_7d"] = velocity, ["youtube_activity"] = activity,
				["search_interest"] = searchInterest, ["influencer_breadth"] = breadth, ["visits_delta_7d"] = delta,
				["acceleration"] = acceleration, ["new_content_count"] = publications, ["creator_breadth_growth"] = creatorGrowth,
				["search_delta"] = searchDelta, ["growth_score"] = growth.Value, ["external_interest_score"] = externalInterest.Value,
				["competition_score"] = product.Competition, ["freshness_score"] = product.Freshness, ["confidence_score"] = product.Confidence.Score
			};
			explanations.Add(new GameScoreExplanationDto(game.UniverseId, components,
				new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
				{
					["popularity"] = popularity.MissingComponents, ["growth"] = growth.MissingComponents,
					["opportunity"] = opportunity.MissingComponents, ["external_interest"] = externalInterest.MissingComponents
				}, limitationsByGame[game.UniverseId].Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
				evidenceByGame[game.UniverseId], youtubeByGame[game.UniverseId], searchByGame[game.UniverseId], product.Evidence));
		}

		var globalLimitations = new List<string>
		{
			"v7_pilot_not_representatively_calibrated", "search_uses_explicit_import_context",
			"tracked_content_sample_not_population", "channel_ids_do_not_prove_independent_creators",
			"competition_is_observed_catalog_relative_not_market_total", "bounded_asynchronous_comparison",
			"external_interest_uses_separate_metric_cohorts_and_asynchronous_windows",
			"external_interest_does_not_establish_independent_sources",
			"nominal_7d_visits_window_without_interpolation"
		};
		ClassificationSuggestionDto[]? classificationEvidence = input.Classifications?
			.OrderBy(row => row.TargetKind, StringComparer.Ordinal).ThenBy(row => row.TargetId, StringComparer.Ordinal)
			.ThenBy(row => row.LabelType, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray();
		if (classificationEvidence?.Any(row => row.Status == "accepted" && row.LabelType == "game_link") != true)
		{
			globalLimitations.Add("external_signals_not_linked_to_games");
		}
		foreach (string source in input.Request.SourceIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
		{
			if (input.Observations.Any(observation => observation.SourceId == source) == false
				&& input.ExternalObservations?.Any(observation => observation.SourceId == source) != true
				&& input.ExternalContent?.Any(content => content.SourceId == source) != true
				&& input.GoogleTrendsImport?.SourceId != source)
			{
				globalLimitations.Add($"source_data_missing:{source}");
			}
		}

		var temporalPolicy = new AnalysisTemporalPolicyDto((int)AnalysisTemporalPolicy.MaximumCurrentAge.TotalSeconds,
			(int)AnalysisTemporalPolicy.BaselineTolerance.TotalSeconds, (int)AnalysisTemporalPolicy.VisitsWindow.TotalSeconds,
			"nearest_observed_to_current_minus_7d_ties_earlier", "count_per_day_actual_elapsed",
			AnalysisTemporalPolicy.VisitsAccelerationWindowDays * 86400, "count_per_day_difference",
			"nearest_observed_to_current_minus_14d_ties_earlier", 1800);
		var searchPolicy = new GoogleTrendsSearchPolicyDto(7, 48 * 3600,
			"last_complete_utc_bucket_end_of_selected_import_no_value_fallback",
			"arithmetic_mean_7_complete_daily_indices", "current_7d_mean_minus_previous_7d_mean",
			"zero_below_one_missing_or_partial_is_unknown_per_window_no_imputation",
			"one_explicit_import_id_no_automatic_selection_or_cross_batch_mixing");
		var externalInterestPolicy = new ExternalInterestPolicyDto(0.50m, 0.50m,
			"0.50_normalized_youtube_activity_plus_0.50_normalized_search_interest_no_renormalization",
			"null_if_either_component_missing_without_weight_redistribution",
			"tracked_youtube_and_selected_manual_search_import_separate_metric_cohorts_asynchronous_windows");
		var explanation = new AnalysisExplanationDto("min_max_0_1_per_temporally_aligned_cohort",
			["sourceId", "metricKey", "unitScale", "comparisonAtUtc", "temporalPolicy", "region", "language",
				"importId", "contextHash", "comparisonWindowEndUtc"],
			globalLimitations.ToArray(), explanations, temporalPolicy, classificationEvidence, searchPolicy, externalInterestPolicy, ProductEvidenceBuilder.Policy);
		return new AnalysisSnapshotDto(snapshotId, ProductAnalyticsPolicy.Version, input.CapturedAtUtc,
			input.PeriodStartUtc, input.PeriodEndUtc, games, explanation);
	}

	private static void AddSearchSample(List<MetricSample> samples, long universeId, string metric, decimal? value,
		GoogleTrendsSearchEvidenceDto evidence)
	{
		if (value.HasValue)
		{
			samples.Add(new MetricSample(universeId, "google_trends", metric, value.Value, "google_trends_relative_index_points",
				evidence.Context?.Region, null, evidence.ImportId, evidence.ContextHash, evidence.WindowEndUtc));
		}
	}

	private static void AddYouTubeSample(List<MetricSample> samples, long universeId, string metric, decimal? value, string unit)
	{
		if (value.HasValue)
		{
			samples.Add(new MetricSample(universeId, "youtube", metric, value.Value, unit, null, null));
		}
	}

	private static MetricSample Sample(ObservationDto observation, long universeId, string metric, decimal value, string unit)
	{
		// All samples belong to this snapshot's common anchor and versioned freshness/baseline policy.
		// Actual windows remain untouched in TemporalEvidence instead of being rewritten as aligned facts.
		return new MetricSample(universeId, observation.SourceId, metric, value, unit, observation.Region, observation.Language);
	}

	private static long ParseUniverseId(string externalEntityId)
	{
		return long.TryParse(externalEntityId, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : 0;
	}

	private static bool IsEligible(ObservationDto observation, AnalysisInput input, DateTime observationStartUtc)
	{
		DateTime earliestUtc = observation.MetricKey == "visits" ? observationStartUtc : input.PeriodStartUtc;
		return observation.SourceId == "roblox" && input.Request.SourceIds.Contains(observation.SourceId)
			&& observation.EntityKind == "game" && observation.DataQuality == "observed"
			&& observation.Value >= 0m && decimal.Truncate(observation.Value) == observation.Value
			&& observation.WindowStartUtc.Kind == DateTimeKind.Utc && observation.WindowEndUtc.Kind == DateTimeKind.Utc
			&& observation.ObservedAtUtc.Kind == DateTimeKind.Utc && observation.CollectedAtUtc.Kind == DateTimeKind.Utc
			&& observation.WindowStartUtc == observation.ObservedAtUtc && observation.WindowEndUtc == observation.ObservedAtUtc
			&& observation.ObservedAtUtc >= earliestUtc && observation.ObservedAtUtc <= input.PeriodEndUtc
			&& observation.CollectedAtUtc >= observation.ObservedAtUtc && observation.CollectedAtUtc <= input.CapturedAtUtc
			&& (input.Request.Regions.Length == 0 || input.Request.Regions.Contains(observation.Region))
			&& (input.Request.Languages.Length == 0 || input.Request.Languages.Contains(observation.Language));
	}

	private static ObservationDto? SelectCurrent(IReadOnlyList<ObservationDto> observations, string metric, string unit,
		AnalysisInput input, List<string> limitations)
	{
		ObservationDto[] candidates = observations.Where(observation => observation.MetricKey == metric && observation.UnitScale == unit
			&& observation.ObservedAtUtc >= input.PeriodStartUtc
			&& observation.ObservedAtUtc >= input.PeriodEndUtc - AnalysisTemporalPolicy.MaximumCurrentAge).ToArray();
		if (candidates.Length == 0)
		{
			limitations.Add(observations.Any(observation => observation.MetricKey == metric && observation.UnitScale == unit)
				? $"current_measurement_stale:{metric}" : $"current_measurement_missing:{metric}");
			return null;
		}
		if (candidates.Select(observation => (observation.Region, observation.Language)).Distinct().Count() != 1)
		{
			limitations.Add($"ambiguous_measurement_scope:{metric}");
			return null;
		}
		DateTime latestUtc = candidates.Max(observation => observation.ObservedAtUtc);
		return SelectAtTime(candidates, latestUtc, metric, limitations);
	}

	private static ObservationDto? SelectBaseline(IReadOnlyList<ObservationDto> observations, ObservationDto current, List<string> limitations)
	{
		DateTime targetUtc = current.ObservedAtUtc - AnalysisTemporalPolicy.VisitsWindow;
		ObservationDto[] candidates = observations.Where(observation => observation.MetricKey == "visits" && observation.UnitScale == "count"
			&& observation.ObservedAtUtc >= targetUtc - AnalysisTemporalPolicy.BaselineTolerance
			&& observation.ObservedAtUtc <= targetUtc + AnalysisTemporalPolicy.BaselineTolerance).ToArray();
		ObservationDto[] sameScope = candidates.Where(observation => observation.Region == current.Region && observation.Language == current.Language).ToArray();
		if (sameScope.Length == 0)
		{
			if (candidates.Length > 0)
			{
				limitations.Add("baseline_scope_mismatch:visits");
			}
			return null;
		}
		DateTime nearestUtc = sameScope.OrderBy(observation => Math.Abs((observation.ObservedAtUtc - targetUtc).Ticks))
			.ThenBy(observation => observation.ObservedAtUtc).First().ObservedAtUtc;
		return SelectAtTime(sameScope, nearestUtc, "visits", limitations);
	}

	private static ObservationDto? SelectAtTime(IEnumerable<ObservationDto> candidates, DateTime observedAtUtc, string metric, List<string> limitations)
	{
		ObservationDto[] selected = candidates.Where(observation => observation.ObservedAtUtc == observedAtUtc).ToArray();
		if (selected.Select(observation => observation.Value).Distinct().Count() != 1)
		{
			limitations.Add($"conflicting_measurements:{metric}");
			return null;
		}
		return selected.OrderByDescending(observation => observation.CollectedAtUtc)
			.ThenBy(observation => observation.Provenance, StringComparer.Ordinal)
			.ThenBy(observation => observation.ExternalEntityId, StringComparer.Ordinal)
			.ThenBy(observation => observation.AdapterVersion, StringComparer.Ordinal).First();
	}

	private static bool HasConsistentVisitsHistory(IEnumerable<ObservationDto> observations, ObservationDto baseline,
		ObservationDto current, List<string> limitations)
	{
		decimal previous = baseline.Value;
		foreach (var group in observations.Where(observation => observation.MetricKey == "visits" && observation.UnitScale == "count"
			&& observation.Region == current.Region && observation.Language == current.Language
			&& observation.ObservedAtUtc >= baseline.ObservedAtUtc && observation.ObservedAtUtc <= current.ObservedAtUtc)
			.GroupBy(observation => observation.ObservedAtUtc).OrderBy(group => group.Key))
		{
			decimal[] values = group.Select(observation => observation.Value).Distinct().ToArray();
			if (values.Length != 1)
			{
				limitations.Add("conflicting_measurements:visits");
				return false;
			}
			if (values[0] < previous)
			{
				limitations.Add("visits_counter_decreased");
				return false;
			}
			previous = values[0];
		}
		return true;
	}

	private static IReadOnlyDictionary<long, decimal?> Normalize(IReadOnlyList<MetricSample> samples, Dictionary<long, List<string>> limitations)
	{
		var values = new Dictionary<long, decimal?>();
		foreach (var cohort in samples.GroupBy(sample => new
		{
			sample.SourceId, sample.MetricKey, sample.UnitScale, sample.Region, sample.Language,
			sample.ImportId, sample.ContextHash, sample.ComparisonWindowEndUtc
		}))
		{
			NormalizationResult normalized = MetricNormalizer.NormalizeWithReason(cohort.ToDictionary(sample => sample.UniverseId, sample => sample.Value));
			foreach ((long universeId, decimal? value) in normalized.Values)
			{
				values.Add(universeId, value);
				if (normalized.UnavailableReason is not null)
				{
					limitations[universeId].Add($"{normalized.UnavailableReason}:{cohort.Key.MetricKey}");
				}
			}
		}
		return values;
	}

	private sealed record MetricSample(long UniverseId, string SourceId, string MetricKey, decimal Value, string UnitScale,
		string? Region, string? Language, Guid? ImportId = null, string? ContextHash = null, DateTime? ComparisonWindowEndUtc = null);
}
