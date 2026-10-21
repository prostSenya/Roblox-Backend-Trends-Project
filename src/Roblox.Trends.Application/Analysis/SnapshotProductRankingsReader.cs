using System.Globalization;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;

namespace Roblox.Trends.Application.Analysis;

/// <summary>Projects a single bounded immutable snapshot; no live metadata or page-local recalculation.</summary>
public sealed class SnapshotProductRankingsReader(IAnalysisJobs jobs) : IProductRankingsReader
{
	private const int MaximumClassifications = 5000;

	public async Task<BackendResult<ProductGameRankingPageDto>> ReadGamesAsync(Guid snapshotId,
		ProductGameRankingQuery query, CancellationToken cancellationToken)
	{
		if (snapshotId == Guid.Empty || query.IsValid == false)
		{
			return BackendResult<ProductGameRankingPageDto>.Invalid("invalid_product_ranking_query");
		}
		var result = await jobs.GetSnapshotAsync(snapshotId, cancellationToken);
		if (result.Kind != BackendResultKind.Success)
		{
			return Failure<ProductGameRankingPageDto>(result.Kind, result.ErrorCode);
		}
		AnalysisSnapshotDto snapshot = result.Value!;
		if (Validate(snapshotId, snapshot) is { } error)
		{
			return BackendResult<ProductGameRankingPageDto>.Unavailable(error);
		}
		cancellationToken.ThrowIfCancellationRequested();
		var labels = CapturedLabels(snapshot).ToLookup(label => label.TargetId, StringComparer.Ordinal);
		IEnumerable<GameListItemDto> games = snapshot.Games.Where(game =>
			(string.IsNullOrWhiteSpace(query.Search) || game.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase))
			&& (query.Phase is null || game.Phase == query.Phase)
			&& Matches(labels, game.UniverseId, "mechanic", query.Mechanic)
			&& Matches(labels, game.UniverseId, "theme", query.Theme));
		var filtered = games.ToArray();
		IOrderedEnumerable<GameListItemDto> ordered = query.SortBy == "name"
			? filtered.OrderBy(game => game.Name, StringComparer.Ordinal).ThenBy(game => game.UniverseId)
			: filtered.OrderBy(game => GameScore(game, query.SortBy) is null)
				.ThenByDescending(game => GameScore(game, query.SortBy)).ThenBy(game => game.UniverseId);
		GameListItemDto[] page = ordered.Skip((query.Pagination.Page - 1) * query.Pagination.PageSize)
			.Take(query.Pagination.PageSize).ToArray();
		var evidence = snapshot.Explanation!.Games.ToDictionary(game => game.UniverseId);
		var reasons = page.ToDictionary(game => game.UniverseId, game => (IReadOnlyList<string>)
			(evidence.TryGetValue(game.UniverseId, out var explanation)
				? explanation.MissingComponents.Values.SelectMany(value => value).Concat(explanation.ProductEvidence?.Reasons ?? []).Distinct().Order(StringComparer.Ordinal).ToArray()
				: ["snapshot_explanation_missing"]));
		return BackendResult<ProductGameRankingPageDto>.Success(new(Context(snapshot), query.SortBy,
			new(page, query.Pagination.Page, query.Pagination.PageSize, filtered.Length), reasons));
	}

	public async Task<BackendResult<ProductLabelRankingPageDto>> ReadLabelsAsync(Guid snapshotId,
		ProductLabelRankingQuery query, CancellationToken cancellationToken)
	{
		if (snapshotId == Guid.Empty || query.IsValid == false)
		{
			return BackendResult<ProductLabelRankingPageDto>.Invalid("invalid_product_ranking_query");
		}
		var result = await jobs.GetSnapshotAsync(snapshotId, cancellationToken);
		if (result.Kind != BackendResultKind.Success)
		{
			return Failure<ProductLabelRankingPageDto>(result.Kind, result.ErrorCode);
		}
		AnalysisSnapshotDto snapshot = result.Value!;
		if (Validate(snapshotId, snapshot) is { } error)
		{
			return BackendResult<ProductLabelRankingPageDto>.Unavailable(error);
		}
		cancellationToken.ThrowIfCancellationRequested();
		var games = snapshot.Games.ToDictionary(game => game.UniverseId.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
		var evidence = snapshot.Explanation!.Games.ToDictionary(game => game.UniverseId);
		List<ProductLabelRankingDto> rows = [];
		foreach (var group in CapturedLabels(snapshot).Where(label => label.LabelType == query.LabelType)
			.GroupBy(label => label.LabelValue, StringComparer.Ordinal))
		{
			cancellationToken.ThrowIfCancellationRequested();
			var members = group.Select(label => label.TargetId).Distinct(StringComparer.Ordinal).Where(games.ContainsKey)
				.Select(id => games[id]).ToArray();
			if (members.Length == 0)
			{
				continue;
			}
			ProductAggregateSample[] samples = members.Select(game =>
			{
				GameProductEvidenceDto? product = evidence.GetValueOrDefault(game.UniverseId)?.ProductEvidence;
				return new ProductAggregateSample(game.UniverseId, product?.OwnerGroup, game.PopularityScore,
					game.GrowthScore, game.OpportunityScore, game.Phase, product?.IndependentExternalConfirmation == true);
			}).ToArray();
			var aggregate = ProductAggregateCalculator.Calculate(samples);
			rows.Add(new(group.Key, aggregate.Games, aggregate.VerifiedOwnerGroups, Score(aggregate.Popularity),
				Score(aggregate.Growth), Score(aggregate.Opportunity), aggregate.Phase, aggregate.KnownPhaseGames,
				aggregate.PhaseCounts, aggregate.Reasons));
		}
		var ordered = query.SortBy == "label" ? rows.OrderBy(row => row.Label, StringComparer.Ordinal)
			: rows.OrderBy(row => LabelScore(row, query.SortBy) is null).ThenByDescending(row => LabelScore(row, query.SortBy))
				.ThenBy(row => row.Label, StringComparer.Ordinal);
		var page = ordered.Skip((query.Pagination.Page - 1) * query.Pagination.PageSize).Take(query.Pagination.PageSize).ToArray();
		return BackendResult<ProductLabelRankingPageDto>.Success(new(Context(snapshot), query.LabelType, query.SortBy,
			new(page, query.Pagination.Page, query.Pagination.PageSize, rows.Count)));
	}

	private static string? Validate(Guid requestedId, AnalysisSnapshotDto snapshot)
	{
		if (snapshot.SnapshotId != requestedId || snapshot.Games.Count > ProductAggregateCalculator.MaximumGames
			|| snapshot.Games.Any(game => game.UniverseId <= 0) || snapshot.Games.Select(game => game.UniverseId).Distinct().Count() != snapshot.Games.Count
			|| snapshot.Explanation?.Classifications?.Count > MaximumClassifications
			|| snapshot.Explanation?.Games.Count > ProductAggregateCalculator.MaximumGames)
		{
			return "snapshot_ranking_capacity_or_identity_invalid";
		}
		return snapshot.AlgorithmVersion == ProductAnalyticsPolicy.Version
			&& snapshot.Explanation?.ProductPolicy?.Version == ProductAnalyticsPolicy.Version
			? null : "product_ranking_policy_unavailable";
	}

	private static IEnumerable<ClassificationSuggestionDto> CapturedLabels(AnalysisSnapshotDto snapshot) =>
		(snapshot.Explanation!.Classifications ?? []).Where(label => label.TargetKind == "game" && label.Status == "accepted"
			&& label.EvidenceCurrent && label.ReviewedAtUtc is { } reviewed && reviewed.Kind == DateTimeKind.Utc
			&& reviewed <= snapshot.CreatedAtUtc && label.ExpiresAtUtc > snapshot.CreatedAtUtc);

	private static bool Matches(ILookup<string, ClassificationSuggestionDto> labels, long universeId, string type, string? value) =>
		string.IsNullOrWhiteSpace(value) || labels[universeId.ToString(CultureInfo.InvariantCulture)]
			.Any(label => label.LabelType == type && label.LabelValue == value);

	private static decimal? GameScore(GameListItemDto game, string sort) => sort switch
	{
		"popularity" => game.PopularityScore, "growth" => game.GrowthScore, _ => game.OpportunityScore
	};

	private static decimal? LabelScore(ProductLabelRankingDto label, string sort) => sort switch
	{
		"popularity" => label.Popularity.Value, "growth" => label.Growth.Value, _ => label.Opportunity.Value
	};

	private static ProductAggregateScoreDto Score(ProductAggregateScore score) =>
		new(score.Value, score.EligibleGames, score.VerifiedOwnerGroups, score.Coverage, score.MissingReason);

	private static ProductRankingContextDto Context(AnalysisSnapshotDto snapshot) => new(snapshot.SnapshotId,
		snapshot.AlgorithmVersion, snapshot.CreatedAtUtc, snapshot.PeriodStartUtc, snapshot.PeriodEndUtc,
		snapshot.Games.Count, "captured_accepted_only", snapshot.Explanation!.ProductPolicy!.Experimental,
		snapshot.Explanation.ProductPolicy.CalibrationStatus,
		["experimental_v7_not_calibrated", "selected_snapshot_not_live_catalog", "overlapping_groups_are_not_unique_market_totals"]);

	private static BackendResult<T> Failure<T>(BackendResultKind kind, string? error) where T : class => kind switch
	{
		BackendResultKind.NotFound => BackendResult<T>.NotFound(),
		BackendResultKind.Invalid => BackendResult<T>.Invalid(error ?? "snapshot_request_invalid"),
		_ => BackendResult<T>.Unavailable(error ?? "snapshot_unavailable")
	};
}
