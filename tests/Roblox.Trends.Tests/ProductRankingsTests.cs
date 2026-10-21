using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ProductRankingsTests
{
	private static readonly DateTime s_atUtc = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);
	private static readonly Guid s_snapshotId = Guid.Parse("31111111-1111-1111-1111-111111111111");

	[Fact]
	public void AggregateUsesPerScoreCoverageKnownZeroAndVerifiedOwnersAtExactBoundaries()
	{
		var samples = Enumerable.Range(1, 5).Select(id => new ProductAggregateSample(id, "owner-" + id % 2,
			id == 5 ? null : id / 10m, id == 5 ? null : 0m, null, "growing", true)).ToArray();
		var result = ProductAggregateCalculator.Calculate(samples);
		Assert.Equal(.25m, result.Popularity.Value);
		Assert.Equal(0m, result.Growth.Value);
		Assert.Equal(.8m, result.Popularity.Coverage);
		Assert.Equal(4, result.Popularity.EligibleGames);
		Assert.Equal("growing", result.Phase);
		Assert.Null(result.Opportunity.Value);
		Assert.Equal("aggregate_insufficient_games", result.Opportunity.MissingReason);

		var incomplete = ProductAggregateCalculator.Calculate(samples.Select(row => row.UniverseId == 4 ? row with { PopularityScore = null } : row).ToArray());
		Assert.Null(incomplete.Popularity.Value);
		Assert.Equal("aggregate_insufficient_coverage", incomplete.Popularity.MissingReason);
		var unverified = ProductAggregateCalculator.Calculate(samples.Select(row => row with { OwnerGroup = null }).ToArray());
		Assert.Equal("aggregate_insufficient_verified_owner_groups", unverified.Popularity.MissingReason);
		Assert.Equal("insufficient_history", unverified.Phase);
	}

	[Fact]
	public void PhaseUsesKnownDenominatorAndDoesNotBorrowScoreCoverageThreshold()
	{
		var samples = Enumerable.Range(1, 10).Select(id => new ProductAggregateSample(id, "owner-" + id % 2,
			null, null, null, id <= 3 ? "growing" : id <= 5 ? "stable" : "insufficient_history", true)).ToArray();
		var aggregate = ProductAggregateCalculator.Calculate(samples);
		Assert.Equal("growing", aggregate.Phase);
		Assert.Equal(5, aggregate.KnownPhaseGames);
		Assert.Equal(5, aggregate.PhaseCounts["insufficient_history"]);
		Assert.Null(aggregate.Growth.Value);
		var mixed = ProductAggregateCalculator.Calculate(samples.Select(row => row.UniverseId == 3 ? row with { Phase = "cooling" } : row).ToArray());
		Assert.Equal("insufficient_history", mixed.Phase);
		Assert.Contains("mixed_phases", mixed.Reasons);
	}

	[Fact]
	public void AggregateHotRequiresAcceptedScoresAndIndependentConfirmation()
	{
		var samples = Enumerable.Range(1, 3).Select(id => new ProductAggregateSample(id, "owner-" + id % 2,
			.8m, .8m, .9m, "hot", true)).ToArray();
		Assert.Equal("hot", ProductAggregateCalculator.Calculate(samples).Phase);
		var unconfirmed = ProductAggregateCalculator.Calculate(samples.Select(row => row.UniverseId == 1 ? row with { IndependentExternalConfirmation = false } : row).ToArray());
		Assert.Equal("insufficient_history", unconfirmed.Phase);
		var lower = ProductAggregateCalculator.Calculate(samples.Select(row => row with { PopularityScore = .799999m }).ToArray());
		Assert.Equal("insufficient_history", lower.Phase);
	}

	[Fact]
	public async Task GamePagesKeepSnapshotScoresStableAndFilterCapturedAcceptedMembership()
	{
		var jobs = new ReadOnlyJobs(Snapshot());
		var reader = new SnapshotProductRankingsReader(jobs);
		var first = (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery(1, 2)), default)).Value!;
		var second = (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery(2, 2)), default)).Value!;
		Assert.Equal(new long[] { 4, 3 }, first.Games.Items.Select(game => game.UniverseId));
		Assert.Equal(new long[] { 2, 1 }, second.Games.Items.Select(game => game.UniverseId));
		Assert.Equal(.4m, first.Games.Items[0].OpportunityScore);
		Assert.Equal(.1m, second.Games.Items[1].OpportunityScore);
		Assert.Equal(5, first.Context.CohortGames);
		Assert.True(first.Context.Experimental);
		Assert.Equal("not_validated", first.Context.CalibrationStatus);

		var filtered = (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery(), Mechanic: "survival"), default)).Value!;
		Assert.Equal(5, filtered.Games.TotalCount);
		var proposed = (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery(), Mechanic: "proposed-only"), default)).Value!;
		Assert.Empty(proposed.Games.Items);
		Assert.Equal(0, proposed.Games.TotalCount);
		Assert.Equal(0, jobs.Mutations);
	}

	[Fact]
	public async Task NullRanksLastAndEqualScoresUseStableUniverseIdOrder()
	{
		var snapshot = Snapshot();
		snapshot = snapshot with { Games = snapshot.Games.Select(game => game.UniverseId is 3 or 4 ? game with { OpportunityScore = .4m } : game).ToArray() };
		var reader = new SnapshotProductRankingsReader(new ReadOnlyJobs(snapshot));
		var page = (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery()), default)).Value!;
		Assert.Equal(new long[] { 3, 4, 2, 1, 5 }, page.Games.Items.Select(game => game.UniverseId));
		Assert.Null(page.Games.Items[^1].OpportunityScore);
	}

	[Fact]
	public async Task LabelsDeduplicateMembershipAndPreserveUnknownCoverage()
	{
		var reader = new SnapshotProductRankingsReader(new ReadOnlyJobs(Snapshot()));
		var page = (await reader.ReadLabelsAsync(s_snapshotId, new(new PageQuery()), default)).Value!;
		var row = Assert.Single(page.Labels.Items);
		Assert.Equal("survival", row.Label);
		Assert.Equal(5, row.Games);
		Assert.Equal(4, row.Opportunity.EligibleGames);
		Assert.Equal(.8m, row.Opportunity.Coverage);
		Assert.Equal(.25m, row.Opportunity.Value);
		Assert.Equal(2, row.VerifiedOwnerGroups);
		Assert.Equal("growing", row.Phase);
		Assert.Contains("overlapping_groups_are_not_unique_market_totals", row.Reasons);
	}

	[Fact]
	public async Task InvalidQueryMissingExpiredAndLegacyPolicyDoNotReturnAFalseRanking()
	{
		var jobs = new ReadOnlyJobs(Snapshot());
		var reader = new SnapshotProductRankingsReader(jobs);
		Assert.Equal(BackendResultKind.Invalid, (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery(0)), default)).Kind);
		Assert.Equal(0, jobs.Reads);
		Assert.Equal(BackendResultKind.NotFound, (await reader.ReadGamesAsync(Guid.NewGuid(), new(new PageQuery()), default)).Kind);
		jobs.Snapshot = jobs.Snapshot with { AlgorithmVersion = "v6-external-interest" };
		var legacy = await reader.ReadLabelsAsync(s_snapshotId, new(new PageQuery()), default);
		Assert.Equal(BackendResultKind.Unavailable, legacy.Kind);
		Assert.Equal("product_ranking_policy_unavailable", legacy.ErrorCode);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadGamesAsync(s_snapshotId, new(new PageQuery()), new CancellationToken(true)));
	}

	[Fact]
	public async Task BoundedFiveHundredGameProjectionKeepsTheFullCohortAndDoesNotMutate()
	{
		var jobs = new ReadOnlyJobs(Snapshot(500));
		var reader = new SnapshotProductRankingsReader(jobs);
		var watch = Stopwatch.StartNew();
		var games = (await reader.ReadGamesAsync(s_snapshotId, new(new PageQuery(2, 100)), default)).Value!;
		var labels = (await reader.ReadLabelsAsync(s_snapshotId, new(new PageQuery()), default)).Value!;
		watch.Stop();
		Assert.Equal(500, games.Context.CohortGames);
		Assert.Equal(100, games.Games.Items.Count);
		Assert.Equal(500, Assert.Single(labels.Labels.Items).Games);
		Assert.Equal(0, jobs.Mutations);
		Console.WriteLine($"Bounded 500-game ranking projection (without storage IO): {watch.Elapsed.TotalMilliseconds:0.###} ms.");
	}

	[Fact]
	public async Task HttpRoutesPreserveContextValidateBeforeStorageAndKeepLegacyUnavailableExplicit()
	{
		var jobs = new ReadOnlyJobs(Snapshot());
		using var factory = new DevelopmentApiFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IAnalysisJobs>();
			services.AddSingleton<IAnalysisJobs>(jobs);
		}));
		using var client = factory.CreateClient();
		using var invalid = await client.GetAsync($"/api/v1/snapshots/{s_snapshotId:D}/rankings/games?pageSize=101");
		Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
		Assert.Equal(0, jobs.Reads);
		using var response = await client.GetAsync($"/api/v1/snapshots/{s_snapshotId:D}/rankings/games?pageSize=2");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.True(response.Headers.CacheControl!.NoStore);
		var games = Assert.IsType<ProductGameRankingPageDto>(await response.Content.ReadFromJsonAsync<ProductGameRankingPageDto>());
		Assert.Equal(s_snapshotId, games.Context.SnapshotId);
		Assert.Equal(ProductAnalyticsPolicy.Version, games.Context.AlgorithmVersion);
		Assert.Equal(s_atUtc, games.Context.PeriodEndUtc);
		Assert.Equal(2, games.Games.Items.Count);
		using var labels = await client.GetAsync($"/api/v1/snapshots/{s_snapshotId:D}/rankings/labels?labelType=mechanic");
		Assert.Equal(HttpStatusCode.OK, labels.StatusCode);
		var labelPage = Assert.IsType<ProductLabelRankingPageDto>(await labels.Content.ReadFromJsonAsync<ProductLabelRankingPageDto>());
		Assert.Equal(5, Assert.Single(labelPage.Labels.Items).Games);
		using var missing = await client.GetAsync($"/api/v1/snapshots/{Guid.NewGuid():D}/rankings/games");
		Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
		jobs.Snapshot = jobs.Snapshot with { AlgorithmVersion = "v6-external-interest" };
		using var legacy = await client.GetAsync($"/api/v1/snapshots/{s_snapshotId:D}/rankings/labels");
		Assert.Equal(HttpStatusCode.ServiceUnavailable, legacy.StatusCode);
		Assert.Contains("product_ranking_policy_unavailable", await legacy.Content.ReadAsStringAsync());
		Assert.Equal(0, jobs.Mutations);
	}

	private static AnalysisSnapshotDto Snapshot(int count = 5)
	{
		var games = Enumerable.Range(1, count).Select(id => new GameListItemDto(id, "snapshot-game-" + id, "developer",
			"not-the-captured-membership", null, null, null, null, null, null, "insufficient_history", "low")).ToArray();
		var request = new AnalysisJobRequestDto("7d", ["roblox"], [], [], new([], null, null), "normal");
		var snapshot = AnalysisSnapshotBuilder.Build(s_snapshotId, new(request, s_atUtc, s_atUtc.AddDays(-7), s_atUtc,
			s_atUtc.AddDays(1), games, []));
		var labels = games.Select(game => Label(game.UniverseId, "survival", "accepted")).ToList();
		labels.Add(Label(1, "survival", "accepted"));
		labels.Add(Label(1, "proposed-only", "suggested"));
		return snapshot with
		{
			Games = games.Select(game => game with { PopularityScore = game.UniverseId == count ? null : Math.Min(game.UniverseId / 10m, 1m),
				GrowthScore = game.UniverseId == count ? null : Math.Min(game.UniverseId / 10m, 1m),
				OpportunityScore = game.UniverseId == count ? null : Math.Min(game.UniverseId / 10m, 1m), Phase = "growing" }).ToArray(),
			Explanation = snapshot.Explanation! with
			{
				Classifications = labels,
				Games = snapshot.Explanation.Games.Select(game => game with { ProductEvidence = game.ProductEvidence! with
					{ OwnerGroup = "reviewed-owner-" + game.UniverseId % 2, IndependentExternalConfirmation = true } }).ToArray()
			}
		};
	}

	private static ClassificationSuggestionDto Label(long id, string label, string status) => new(Guid.NewGuid(), "game",
		id.ToString(CultureInfo.InvariantCulture), "mechanic", label, "manual", "manual", status,
		new("manual", "fixture", "accepted fixture membership", "game", s_atUtc.AddDays(-1)), "reviewer", s_atUtc.AddMinutes(-1),
		"fixture", s_atUtc.AddDays(-1), s_atUtc.AddDays(1));

	private sealed class ReadOnlyJobs(AnalysisSnapshotDto snapshot) : IAnalysisJobs
	{
		public AnalysisSnapshotDto Snapshot { get; set; } = snapshot;
		public int Reads { get; private set; }
		public int Mutations { get; private set; }

		public Task<BackendResult<AnalysisSnapshotDto>> GetSnapshotAsync(Guid snapshotId, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Reads++;
			return Task.FromResult(snapshotId == Snapshot.SnapshotId ? BackendResult<AnalysisSnapshotDto>.Success(Snapshot)
				: BackendResult<AnalysisSnapshotDto>.NotFound());
		}

		public Task<BackendResult<JobAcceptedDto>> CreateAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken)
		{
			Mutations++;
			throw new InvalidOperationException("A ranking GET must not create analysis jobs.");
		}

		public Task<BackendResult<AnalysisJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
