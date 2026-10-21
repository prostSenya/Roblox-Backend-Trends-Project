using System.Globalization;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;

namespace Roblox.Trends.Infrastructure.Analysis;

internal static class ProductEvidenceBuilder
{
	public static ProductAnalyticsPolicyDto Policy => new(ProductAnalyticsPolicy.Version, true,
		"selected_retained_snapshot_catalog_not_platform_population", ProductAnalyticsPolicy.FreshnessDays,
		ProductAnalyticsPolicy.CompetitionGamesWeight, ProductAnalyticsPolicy.CompetitionOwnersWeight,
		ProductAnalyticsPolicy.MinimumPreviousVisitsPerDay, ProductAnalyticsPolicy.GrowthRelativeThreshold,
		ProductAnalyticsPolicy.HotScoreThreshold, ProductAnalyticsPolicy.AnomalyIncreaseFactor,
		ProductAnalyticsPolicy.AnomalyRemainingFraction, ProductAnalyticsPolicy.ConfidenceMediumThreshold,
		ProductAnalyticsPolicy.ConfidenceHighThreshold, ProductAnalyticsPolicy.MinimumAggregateGames,
		ProductAnalyticsPolicy.MinimumAggregateOwnerGroups, ProductAnalyticsPolicy.MinimumAggregateCoverage,
		ProductAnalyticsPolicy.AggregatePhaseShare, "min_max_per_comparable_metric_cohort_constant_is_null",
		"null_no_weight_redistribution_unknown_not_zero", "minimum_of_component_history_verified_origin_quality_coverage",
		"half_normalized_active_peer_games_plus_half_normalized_verified_peer_owner_groups",
		"ordered_signed_visits_velocity_thresholds_with_review_and_independent_confirmation",
		ProductAnalyticsPolicy.CalibrationStatus);

	public static IReadOnlyDictionary<long, ProductContext> BuildContexts(AnalysisInput input,
		IReadOnlyDictionary<long, int?> ccuByGame)
	{
		ILookup<string, ClassificationSuggestionDto> gameLabels = (input.Classifications ?? [])
			.Where(label => label.TargetKind == "game").ToLookup(label => label.TargetId, StringComparer.Ordinal);
		ILookup<Guid, ExternalContentDto> contentById = (input.ExternalContent ?? []).ToLookup(content => content.Id);
		var externalOrigins = (input.Classifications ?? []).Where(label => label.TargetKind == "external_entity"
			&& label.LabelType == "origin_group" && Guid.TryParse(label.TargetId, out Guid id)
			&& contentById[id].Any(content => IsCurrentAccepted(label, input, content.PersistedAtUtc)))
			.GroupBy(label => (Id: Guid.Parse(label.TargetId), Parent: label.Evidence!.TargetPersistedAtUtc))
			.ToDictionary(group => group.Key, group => group.OrderBy(label => label.Id).ToArray());
		ILookup<string, ObservationDto> viewsById = (input.ExternalObservations ?? [])
			.Where(point => point.SourceId == "youtube").ToLookup(point => point.ExternalEntityId, StringComparer.Ordinal);
		var previousViews = new Dictionary<string, PreviousYouTubeEvidence>(StringComparer.Ordinal);
		foreach (string externalId in (input.ExternalContent ?? []).Where(content => content.SourceId == "youtube")
			.Select(content => content.ExternalEntityId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
		{
			var reasons = new List<string>();
			AnalysisInput previousWindow = input with { PeriodEndUtc = input.PeriodEndUtc.AddDays(-7), ExternalObservations = viewsById[externalId].ToArray() };
			decimal? rate = YouTubeIndicatorBuilder.BuildViewPair(previousWindow, externalId, reasons).Rate;
			previousViews.Add(externalId, new PreviousYouTubeEvidence(rate, reasons.ToArray()));
		}
		var shared = new SharedEvidence(externalOrigins, previousViews);
		var contexts = new SortedDictionary<long, ProductContext>();
		foreach (GameListItemDto game in input.Games.OrderBy(game => game.UniverseId))
		{
			string id = game.UniverseId.ToString(CultureInfo.InvariantCulture);
			ClassificationSuggestionDto[] labels = gameLabels[id]
				.Where(label => IsCurrentAccepted(label, input, GamePersistedAt(input, game.UniverseId)))
				.OrderBy(label => label.Id).ToArray();
			string[] owners = Values(labels, "owner_group");
			string? owner = owners.Length == 1 ? owners[0] : null;
			string[] mechanics = Values(labels, "mechanic");
			string[] themes = Values(labels, "theme");
			string[] formats = Values(labels, "social_format");
			var reasons = new List<string> { "competition_is_observed_catalog_relative_not_market_total",
				"v7_pilot_not_representatively_calibrated", "search_origin_independence_not_reviewed" };
			if (owner is null) reasons.Add("competition_owner_group_missing_or_ambiguous");
			if (mechanics.Length == 0 || themes.Length == 0 || formats.Length == 0)
				reasons.Add("competition_classification_missing");
			DateTime? created = input.GameCreatedAtUtc?.TryGetValue(game.UniverseId, out DateTime officialCreated) == true ? officialCreated : null;
			decimal? freshness = ProductAnalyticsPolicy.CalculateFreshness(input.PeriodEndUtc, created);
			if (freshness is null) reasons.Add("creation_time_invalid_or_missing");
			contexts.Add(game.UniverseId, new ProductContext(game.UniverseId, owner, mechanics, themes, formats,
				labels, created, freshness, reasons, shared));
		}
		ProductContext[] comparable = contexts.Values.Where(context => context.IsCompetitionEligible).ToArray();
		bool completeCompetitionScope = comparable.Length == contexts.Count
			&& contexts.Keys.All(id => ccuByGame.GetValueOrDefault(id).HasValue);
		var gameCounts = new Dictionary<long, decimal>();
		var ownerCounts = new Dictionary<long, decimal>();
		foreach (ProductContext target in completeCompetitionScope ? comparable : [])
		{
			ProductContext[] peers = comparable.Where(peer => peer.UniverseId != target.UniverseId
				&& peer.OwnerGroup != target.OwnerGroup && ccuByGame.GetValueOrDefault(peer.UniverseId) > 0
				&& peer.Mechanics.Overlaps(target.Mechanics)
				&& peer.Themes.Overlaps(target.Themes)
				&& peer.SocialFormats.Overlaps(target.SocialFormats)).ToArray();
			target.PeerGames = peers.Length;
			target.PeerOwnerGroups = peers.Select(peer => peer.OwnerGroup).Distinct(StringComparer.Ordinal).Count();
			gameCounts.Add(target.UniverseId, target.PeerGames.Value);
			ownerCounts.Add(target.UniverseId, target.PeerOwnerGroups.Value);
		}
		NormalizationResult normalizedGames = MetricNormalizer.NormalizeWithReason(gameCounts);
		NormalizationResult normalizedOwners = MetricNormalizer.NormalizeWithReason(ownerCounts);
		foreach (ProductContext context in contexts.Values)
		{
			if (!completeCompetitionScope) context.Reasons.Add("competition_scope_incomplete_no_peer_zero_imputation");
			context.CompetitionScore = ProductAnalyticsPolicy.CalculateCompetition(
				normalizedGames.Values.GetValueOrDefault(context.UniverseId), normalizedOwners.Values.GetValueOrDefault(context.UniverseId));
			if (context.CompetitionScore is null && context.IsCompetitionEligible && completeCompetitionScope)
				context.Reasons.Add("insufficient_comparison:competition");
			if (comparable.Length != contexts.Count)
				context.Reasons.Add($"competition_unclassified_or_unverified_candidates:{contexts.Count - comparable.Length}");
		}
		return contexts;
	}

	public static ProductEvaluation Evaluate(AnalysisInput input, ProductContext context,
		GameTemporalEvidenceDto temporal, YouTubeIndicatorsDto youtube, GoogleTrendsSearchEvidenceDto search,
		IReadOnlyList<decimal?> components, decimal? growth, decimal? popularity, IReadOnlyList<string> limitations)
	{
		var reasons = new List<string>(context.Reasons);
		var classificationIds = context.Labels.Select(label => label.Id).ToHashSet();
		var origins = new SortedSet<string>(StringComparer.Ordinal);
		string[] gameOrigins = Values(context.Labels, "origin_group");
		if (gameOrigins.Length == 1 && (temporal.Ccu is not null || temporal.VisitsCurrent is not null))
			origins.Add(gameOrigins[0]);
		else reasons.Add("roblox_origin_group_missing_or_ambiguous");

		decimal previousActivity = 0m;
		bool previousComplete = youtube.Videos.Count > 0 && youtube.ActivityViewsPerDay.HasValue;
		bool independentPositive = false;
		foreach (YouTubeVideoEvidenceDto video in youtube.Videos.OrderBy(video => video.Content.Id))
		{
			PreviousYouTubeEvidence previous = context.Shared.PreviousViews[video.Content.ExternalEntityId];
			decimal? rate = previous.Rate;
			previousComplete &= rate.HasValue;
			if (rate.HasValue)
			{
				try { previousActivity += rate.Value; }
				catch (OverflowException) { previousComplete = false; reasons.Add("previous_youtube_activity_overflow"); }
			}
			reasons.AddRange(previous.Reasons.Select(reason => $"previous_youtube:{reason}"));
			ClassificationSuggestionDto[] originLabels = context.Shared.ExternalOrigins.GetValueOrDefault(
				(video.Content.Id, video.Content.PersistedAtUtc)) ?? [];
			string[] externalOrigins = Values(originLabels, "origin_group");
			if (externalOrigins.Length == 1 && video.ViewsPerDay.HasValue)
			{
				origins.Add(externalOrigins[0]);
				classificationIds.UnionWith(originLabels.Select(label => label.Id));
				independentPositive |= gameOrigins.Length == 1 && externalOrigins[0] != gameOrigins[0]
					&& rate.HasValue && video.ViewsPerDay > rate;
			}
			else reasons.Add("youtube_origin_group_missing_or_ambiguous");
		}
		decimal? previousYouTube = previousComplete ? previousActivity : null;
		bool youtubePositive = previousYouTube.HasValue && youtube.ActivityViewsPerDay > previousYouTube;
		bool externalPositive = youtubePositive || search.Delta > 0m;
		bool confirmed = youtubePositive && independentPositive && origins.Count >= 2;
		bool anomalyConfirmed = context.Labels.Any(label => label.LabelType == "anomaly_review"
			&& label.LabelValue == "confirmed_change" && temporal.VisitsCurrent is not null && temporal.VisitsBaseline is not null
			&& label.Evidence?.EvidenceField == "visits_velocity_change"
			&& label.Evidence.EvidenceObservedAtUtc == temporal.VisitsCurrent.ObservedAtUtc
			&& label.Evidence.EvidenceWindowStartUtc == temporal.VisitsBaseline.ObservedAtUtc);
		bool critical = limitations.Any(IsCritical);
		ProductPhase phase = ProductAnalyticsPolicy.EvaluatePhase(temporal.Acceleration?.PreviousVelocityPerDay,
			temporal.VisitsVelocityPerDay, growth, popularity, temporal.VisitsCurrent is not null, critical,
			externalPositive, confirmed, anomalyConfirmed);
		if (phase.Reason is not null) reasons.Add(phase.Reason);
		int anchors = (temporal.VisitsCurrent is null ? 0 : 1) + (temporal.VisitsBaseline is null ? 0 : 1)
			+ (temporal.Acceleration?.PreviousVelocityPerDay.HasValue == true ? 1 : 0);
		int youtubeWindows = (youtube.ActivityViewsPerDay.HasValue ? 1 : 0) + (previousYouTube.HasValue ? 1 : 0);
		int searchWindows = (search.InterestMean7d.HasValue ? 1 : 0) + (search.PreviousMean7d.HasValue ? 1 : 0);
		bool automatic = temporal.Ccu is not null || temporal.VisitsCurrent is not null || youtube.ActivityViewsPerDay.HasValue;
		ProductConfidence confidence = ProductAnalyticsPolicy.EvaluateConfidence(components.Count(value => value.HasValue),
			anchors, youtubeWindows, searchWindows, origins.Count, !critical && !phase.PendingAnomalyReview, automatic);
		if (!automatic && search.InterestMean7d.HasValue) confidence = confidence with { Label = "manual" };
		if (confidence.HistoryCoverage < 1m) reasons.Add("product_history_coverage_incomplete");
		if (confidence.IndependenceCoverage < 1m) reasons.Add("verified_independent_origins_insufficient");
		decimal? age = context.FreshnessScore.HasValue && context.CreatedAtUtc is DateTime created
			? (input.PeriodEndUtc - created).Ticks / (decimal)TimeSpan.TicksPerDay : null;
		string[] orderedReasons = reasons.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
		var evidence = new GameProductEvidenceDto(context.CreatedAtUtc, age, context.PeerGames, context.PeerOwnerGroups,
			context.OwnerGroup, classificationIds.Order().ToArray(), origins.ToArray(), confidence.ComponentsCoverage,
			confidence.HistoryCoverage, confidence.IndependenceCoverage, confidence.QualityCoverage, confidence.Score,
			phase.RelativeVelocityChange, previousYouTube, confirmed, anomalyConfirmed, orderedReasons);
		return new ProductEvaluation(context.CompetitionScore, context.FreshnessScore, confidence, phase, evidence);
	}

	private static DateTime? GamePersistedAt(AnalysisInput input, long id) => input.GamePersistedAtUtc?.GetValueOrDefault(id);

	private static bool IsCurrentAccepted(ClassificationSuggestionDto label, AnalysisInput input, DateTime? parentPersisted)
	{
		bool manualIdentity = label.LabelType is "owner_group" or "origin_group" or "social_format" or "anomaly_review";
		return label.Status == "accepted" && label.EvidenceCurrent && label.Evidence is not null
			&& !string.IsNullOrWhiteSpace(label.LabelValue) && parentPersisted is DateTime parent && parent.Kind == DateTimeKind.Utc
			&& parent <= input.CapturedAtUtc && label.PersistedAtUtc >= parent
			&& label.Evidence.TargetPersistedAtUtc == parent
			&& label.PersistedAtUtc.Kind == DateTimeKind.Utc && label.PersistedAtUtc <= input.CapturedAtUtc
			&& label.ExpiresAtUtc.Kind == DateTimeKind.Utc && label.ExpiresAtUtc > input.CapturedAtUtc
			&& (label.Evidence.EvidenceObservedAtUtc is not DateTime observed || observed.Kind == DateTimeKind.Utc
				&& observed <= input.CapturedAtUtc && (label.ReviewedAtUtc is null || observed <= label.ReviewedAtUtc))
			&& (label.ReviewedAtUtc is null ? !manualIdentity : label.ReviewedAtUtc.Value.Kind == DateTimeKind.Utc
				&& label.ReviewedAtUtc <= input.CapturedAtUtc && label.ReviewedAtUtc >= label.PersistedAtUtc)
			&& (!manualIdentity || !string.IsNullOrWhiteSpace(label.ReviewedBy));
	}

	private static string[] Values(IEnumerable<ClassificationSuggestionDto> labels, string type) => labels
		.Where(label => label.LabelType == type).Select(label => label.LabelValue)
		.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

	private static bool IsCritical(string reason) => reason.StartsWith("conflicting_measurements:", StringComparison.Ordinal)
		|| reason.Contains("counter_decreased", StringComparison.Ordinal) || reason.Contains("conflicting_view_measurements", StringComparison.Ordinal)
		|| reason.Contains("acceleration_conflicting", StringComparison.Ordinal) || reason.Contains("incompatible_adapter_version", StringComparison.Ordinal);

	internal sealed class ProductContext(long universeId, string? ownerGroup, string[] mechanics, string[] themes,
		string[] socialFormats, ClassificationSuggestionDto[] labels, DateTime? createdAtUtc, decimal? freshnessScore, List<string> reasons,
		SharedEvidence shared)
	{
		public long UniverseId { get; } = universeId;
		public string? OwnerGroup { get; } = ownerGroup;
		public IReadOnlySet<string> Mechanics { get; } = mechanics.ToHashSet(StringComparer.Ordinal);
		public IReadOnlySet<string> Themes { get; } = themes.ToHashSet(StringComparer.Ordinal);
		public IReadOnlySet<string> SocialFormats { get; } = socialFormats.ToHashSet(StringComparer.Ordinal);
		public ClassificationSuggestionDto[] Labels { get; } = labels;
		public DateTime? CreatedAtUtc { get; } = createdAtUtc;
		public decimal? FreshnessScore { get; } = freshnessScore;
		public List<string> Reasons { get; } = reasons;
		public SharedEvidence Shared { get; } = shared;
		public bool IsCompetitionEligible => OwnerGroup is not null && Mechanics.Count > 0 && Themes.Count > 0 && SocialFormats.Count > 0;
		public int? PeerGames { get; set; }
		public int? PeerOwnerGroups { get; set; }
		public decimal? CompetitionScore { get; set; }
	}

	internal sealed record ProductEvaluation(decimal? Competition, decimal? Freshness, ProductConfidence Confidence,
		ProductPhase Phase, GameProductEvidenceDto Evidence);

	internal sealed record PreviousYouTubeEvidence(decimal? Rate, IReadOnlyList<string> Reasons);

	internal sealed record SharedEvidence(
		IReadOnlyDictionary<(Guid Id, DateTime Parent), ClassificationSuggestionDto[]> ExternalOrigins,
		IReadOnlyDictionary<string, PreviousYouTubeEvidence> PreviousViews);
}
