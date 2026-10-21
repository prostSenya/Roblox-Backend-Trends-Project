using System.Text.Json;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;

namespace Roblox.Trends.Infrastructure.Analysis;

public sealed class AnalysisJobHandler(IAnalysisInputReader reader, ISnapshotStore snapshots, TimeProvider timeProvider)
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<bool> ExecuteAsync(JobLease job, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		if (job.JobType != "analysis")
		{
			throw new ArgumentException("analysis_job_type_required", nameof(job));
		}
		AnalysisJobRequestDto? request = JsonSerializer.Deserialize<AnalysisJobRequestDto>(job.PayloadJson, s_jsonOptions);
		if (request is null || AnalysisOptions.IsSupported(request) == false)
		{
			throw new ArgumentException("analysis_options_not_supported", nameof(job));
		}

		AnalysisInput input = await reader.ReadAsync(request, cancellationToken);
		if (input.EarliestExpiryUtc <= timeProvider.GetUtcNow().UtcDateTime)
		{
			throw new InvalidOperationException("analysis_inputs_expired");
		}
		AnalysisSnapshotDto snapshot = AnalysisSnapshotBuilder.Build(job.JobId, input);
		string inputsJson = JsonSerializer.Serialize(new
		{
			algorithmVersion = snapshot.AlgorithmVersion,
			parameters = new
			{
				normalization = snapshot.Explanation!.Normalization, missingComponents = "null_without_weight_redistribution",
				constantOrSingleCohort = "insufficient_comparison", visitsDeltaWindow = "nominal_7d_nearest_observed_no_interpolation",
				temporalPolicy = snapshot.Explanation.TemporalPolicy, velocityDuration = "actual_elapsed_days",
				observationStartUtc = AnalysisTemporalPolicy.GetObservationStartUtc(input.PeriodStartUtc, input.PeriodEndUtc),
				googleTrendsImportId = input.Request.GoogleTrendsImportId,
				searchPolicy = snapshot.Explanation.SearchPolicy,
				externalInterestPolicy = snapshot.Explanation.ExternalInterestPolicy,
				productPolicy = snapshot.Explanation.ProductPolicy,
				visitsAcceleration = new
				{
					formula = "current_week_visits_per_actual_day_minus_previous_week_visits_per_actual_day",
					unit = "count_per_day_difference", currentBaselineDays = 7, previousBaselineDays = 14,
					baselineAnchor = "current_observed_at_utc", baselineToleranceSeconds = 900,
					baselineSelection = "nearest_observed_ties_earlier_no_interpolation",
					previousIntervalMaximumDeviationSeconds = 1800,
					history = "same_adapter_version_monotonic_observed_same_scope",
					missingData = "null_without_affecting_valid_latest_week_metrics"
				},
				youtube = new
				{
					scope = "tracked_accepted_linked_youtube_videos", publicationWindowDays = 7, previousWindowDays = 7,
					activity = "sum_per_video_views_delta_divided_by_actual_elapsed_days",
					newContent = "distinct_publications_in_(end_minus_7d,end]",
					breadth = "distinct_current_channel_ids_of_publications_in_window",
					creatorGrowth = "current_week_breadth_minus_previous_week_breadth",
					maximumMetadataAgeSeconds = 900, maximumCurrentAgeSeconds = 900, baselineToleranceSeconds = 900,
					missingData = "null_per_component_without_partial_coverage_or_imputation",
					viewHistory = "same_adapter_version_monotonic_observed_global_counter",
					minimumCompatibleViewDateUtc = new DateTime(2026, 8, 25, 0, 0, 0, DateTimeKind.Utc)
				},
				popularityWeights = new[] { 0.40m, 0.25m, 0.20m, 0.10m, 0.05m },
				growthWeights = new[] { 0.35m, 0.25m, 0.15m, 0.15m, 0.10m },
				opportunityWeights = new[] { 0.35m, 0.25m, 0.20m, 0.10m, 0.10m },
				competitionTransform = "1_minus_normalized_competition",
				phaseThresholds = snapshot.Explanation.ProductPolicy?.PhaseRule,
				confidenceFormula = snapshot.Explanation.ProductPolicy?.ConfidenceRule
			},
			input,
			explanation = snapshot.Explanation
		}, s_jsonOptions);
		return await snapshots.SaveAndCompleteAsync(job.JobId, job.LeaseToken, snapshot, input.EarliestExpiryUtc, inputsJson, cancellationToken);
	}
}
