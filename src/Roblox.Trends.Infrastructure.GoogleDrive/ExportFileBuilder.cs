using System.Globalization;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public static class ExportFileBuilder
{
	private const int MaximumFileBytes = 4 * 1024 * 1024;
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public static ExportFile Build(AnalysisSnapshotDto snapshot, string format)
	{
		ArgumentNullException.ThrowIfNull(snapshot);
		if (format is not ("json" or "csv"))
		{
			throw new ArgumentException("Supported export formats are json and csv.", nameof(format));
		}

		byte[] content = format == "json" ? JsonSerializer.SerializeToUtf8Bytes(snapshot, s_jsonOptions) : BuildCsv(snapshot);
		if (content.Length > MaximumFileBytes)
		{
			throw new JobExecutionException("export_too_large");
		}
		return new ExportFile($"roblox-trends-{snapshot.SnapshotId:N}.{format}", format == "json" ? "application/json" : "text/csv", content);
	}

	private static byte[] BuildCsv(AnalysisSnapshotDto snapshot)
	{
		var builder = new StringBuilder();
		bool includesProduct = snapshot.Explanation?.ProductPolicy is not null;
		builder.Append("snapshotId,algorithmVersion,createdAtUtc,periodStartUtc,periodEndUtc,universeId,name,developerName,mainMechanic,theme,visitsDelta7d,ccuNow,popularityScore,growthScore,opportunityScore,phase,confidence,ccuObservedAtUtc,visitsBaselineAtUtc,visitsCurrentAtUtc,visitsElapsedSeconds,visitsBaselineOffsetSeconds,visitsVelocityPerDay,visitsWindowApproximate,maximumCurrentAgeSeconds,baselineToleranceSeconds,visitsWindowSeconds,baselineSelection,velocityUnit,temporalEvidenceJson,classificationsJson,youtubeActivityViewsPerDay,youtubeNewContentCount7d,youtubeDistinctChannels7d,youtubeCreatorBreadthGrowth7d,youtubeLinkedVideoCount,youtubeCompleteViewPairCount,youtubeIndicatorsJson,visitsPreviousBaselineAtUtc,visitsPreviousElapsedSeconds,visitsPreviousBaselineOffsetSeconds,visitsPreviousVelocityPerDay,visitsVelocityChangePerDay,visitsAccelerationWindowApproximate,accelerationEvidenceJson,accelerationWindowSeconds,accelerationUnit,accelerationBaselineSelection,previousIntervalMaximumDeviationSeconds,searchImportId,searchContextHash,searchWindowEndUtc,searchCurrentWindowStartUtc,searchPreviousWindowStartUtc,searchInterestMean7d,searchPreviousMean7d,searchDelta,searchCurrentUsablePointCount,searchPreviousUsablePointCount,searchEvidenceJson,searchPolicyJson,externalInterestScore,externalInterestPolicyJson\r\n");
		if (includesProduct)
		{
			builder.Insert(builder.Length - 2, ",competitionScore,freshnessScore,confidenceScore,normalizedComponentsJson,missingComponentsJson,productPolicyJson,productEvidenceJson");
		}
		AnalysisTemporalPolicyDto? policy = snapshot.Explanation?.TemporalPolicy;
		ExternalInterestPolicyDto? externalInterestPolicy = snapshot.Explanation?.ExternalInterestPolicy;
		foreach (GameListItemDto game in snapshot.Games)
		{
			GameScoreExplanationDto? gameExplanation = snapshot.Explanation?.Games.FirstOrDefault(explanation => explanation.UniverseId == game.UniverseId);
			GameTemporalEvidenceDto? evidence = gameExplanation?.TemporalEvidence;
			VisitsAccelerationEvidenceDto? acceleration = evidence?.Acceleration;
			YouTubeIndicatorsDto? youtube = gameExplanation?.YouTubeIndicators;
			GoogleTrendsSearchEvidenceDto? search = gameExplanation?.SearchIndicators;
			string gameId = game.UniverseId.ToString(CultureInfo.InvariantCulture);
			ClassificationSuggestionDto[]? classifications = snapshot.Explanation?.Classifications?
				.Where(item => item.TargetKind == "game" && item.TargetId == gameId
					|| item.TargetKind == "external_entity" && item.LabelType == "game_link" && item.LabelValue == gameId)
				.ToArray();
			string[] cells =
			[
				snapshot.SnapshotId.ToString("D"), Text(snapshot.AlgorithmVersion), snapshot.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture),
				snapshot.PeriodStartUtc.ToString("O", CultureInfo.InvariantCulture), snapshot.PeriodEndUtc.ToString("O", CultureInfo.InvariantCulture),
				game.UniverseId.ToString(CultureInfo.InvariantCulture), Text(game.Name), Text(game.DeveloperName), Text(game.MainMechanic), Text(game.Theme),
				Number(game.VisitsDelta7d), game.CcuNow?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
				Number(game.PopularityScore), Number(game.GrowthScore), Number(game.OpportunityScore), Text(game.Phase), Text(game.Confidence),
				Timestamp(evidence?.Ccu?.ObservedAtUtc), Timestamp(evidence?.VisitsBaseline?.ObservedAtUtc), Timestamp(evidence?.VisitsCurrent?.ObservedAtUtc),
				Number(evidence?.VisitsElapsedSeconds), Number(evidence?.BaselineOffsetSeconds), Number(evidence?.VisitsVelocityPerDay),
				evidence?.IsApproximateVisitsWindow?.ToString().ToLowerInvariant() ?? string.Empty,
				Number(policy?.MaximumCurrentAgeSeconds), Number(policy?.BaselineToleranceSeconds), Number(policy?.VisitsWindowSeconds),
				Text(policy?.BaselineSelection), Text(policy?.VelocityUnit),
				evidence is null ? string.Empty : Text(JsonSerializer.Serialize(evidence, s_jsonOptions)),
				classifications is null ? string.Empty : Text(JsonSerializer.Serialize(classifications, s_jsonOptions)),
				Number(youtube?.ActivityViewsPerDay), Number(youtube?.NewContentCount7d), Number(youtube?.DistinctChannels7d),
				Number(youtube?.CreatorBreadthGrowth7d), Number(youtube?.LinkedVideoCount), Number(youtube?.CompleteViewPairCount),
				youtube is null ? string.Empty : Text(JsonSerializer.Serialize(youtube, s_jsonOptions)),
				Timestamp(acceleration?.PreviousBaseline?.ObservedAtUtc), Number(acceleration?.PreviousElapsedSeconds),
				Number(acceleration?.PreviousBaselineOffsetSeconds), Number(acceleration?.PreviousVelocityPerDay),
				Number(acceleration?.VelocityChangePerDay), acceleration?.IsApproximateWindow?.ToString().ToLowerInvariant() ?? string.Empty,
				acceleration is null ? string.Empty : Text(JsonSerializer.Serialize(acceleration, s_jsonOptions)),
				Number(policy?.AccelerationWindowSeconds), Text(policy?.AccelerationUnit), Text(policy?.AccelerationBaselineSelection),
				Number(policy?.PreviousIntervalMaximumDeviationSeconds),
				search?.ImportId?.ToString("D") ?? string.Empty, Text(search?.ContextHash), Timestamp(search?.WindowEndUtc),
				Timestamp(search?.CurrentWindowStartUtc), Timestamp(search?.PreviousWindowStartUtc), Number(search?.InterestMean7d),
				Number(search?.PreviousMean7d), Number(search?.Delta), Number(search?.CurrentUsablePointCount), Number(search?.PreviousUsablePointCount),
				search is null ? string.Empty : Text(JsonSerializer.Serialize(search, s_jsonOptions)),
				snapshot.Explanation?.SearchPolicy is null ? string.Empty : Text(JsonSerializer.Serialize(snapshot.Explanation.SearchPolicy, s_jsonOptions)),
				externalInterestPolicy is not null && gameExplanation?.NormalizedComponents.TryGetValue("external_interest_score", out decimal? externalInterest) == true
					? Number(externalInterest) : string.Empty,
				externalInterestPolicy is null ? string.Empty : Text(JsonSerializer.Serialize(externalInterestPolicy, s_jsonOptions))
			];
			builder.AppendJoin(',', cells);
			if (includesProduct)
			{
				string[] productCells =
				[
					Number(gameExplanation?.NormalizedComponents.GetValueOrDefault("competition_score")),
					Number(gameExplanation?.NormalizedComponents.GetValueOrDefault("freshness_score")),
					Number(gameExplanation?.NormalizedComponents.GetValueOrDefault("confidence_score")),
					gameExplanation is null ? string.Empty : Text(JsonSerializer.Serialize(gameExplanation.NormalizedComponents, s_jsonOptions)),
					gameExplanation is null ? string.Empty : Text(JsonSerializer.Serialize(gameExplanation.MissingComponents, s_jsonOptions)),
					Text(JsonSerializer.Serialize(snapshot.Explanation!.ProductPolicy, s_jsonOptions)),
					gameExplanation?.ProductEvidence is null ? string.Empty : Text(JsonSerializer.Serialize(gameExplanation.ProductEvidence, s_jsonOptions))
				];
				builder.Append(',').AppendJoin(',', productCells);
			}
			builder.Append("\r\n");
		}
		return Encoding.UTF8.GetBytes(builder.ToString());
	}

	private static string Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
	private static string Timestamp(DateTime? value) => value?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;

	private static string Text(string? value)
	{
		if (value is null)
		{
			return string.Empty;
		}
		ReadOnlySpan<char> significant = value.AsSpan().TrimStart();
		bool mayBeFormula = significant.Length > 0 && significant[0] is '=' or '+' or '-' or '@';
		if (mayBeFormula || value.Length > 0 && value[0] is '\t' or '\r' or '\n')
		{
			value = "'" + value;
		}
		return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
	}
}
