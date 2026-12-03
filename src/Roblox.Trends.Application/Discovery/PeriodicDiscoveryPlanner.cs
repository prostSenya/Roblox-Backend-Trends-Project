using System.Text.Json;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Database-only staging of the current occurrence; roots are frozen atomically.</summary>
public sealed class PeriodicDiscoveryPlanner(
	IDiscoveryWorkQueue queue, DiscoveryQueryGenerator queries,
	IDiscoveryRecommendationSeedSource recommendationSeeds, IDiscoveryCreatorSeedSource creatorSeeds,
	TimeProvider clock)
{
	public async Task<DiscoveryStageResult> StageBootstrapSearchAsync(
		DiscoveryBootstrapConfiguration? configuration, CancellationToken cancellationToken)
	{
		if (configuration is null)
		{
			return new("disabled", 0, 0, 0, 0, 0);
		}
		DiscoveryBootstrapPolicy.Validate(configuration);
		configuration = configuration with { Queries = DiscoveryBootstrapPolicy.NormalizeQueries(configuration.Queries) };
		DateTime now = clock.GetUtcNow().UtcDateTime;
		if (now < configuration.StartedAtUtc)
		{
			return new("not_started", 0, 0, 0, 0, 0);
		}
		if (now >= configuration.EndsAtUtc)
		{
			return new("expired", 0, 0, 0, 0, 0);
		}
		DiscoveryWorkPlan plan = DiscoveryBootstrapPolicy.CreatePlan(configuration);
		if (await queue.ReadPlanStatusAsync(plan.PlanKey, cancellationToken) is { } retained)
		{
			return new(retained.WorkCount == 0 ? "already_staged_empty" : "already_staged",
				retained.WorkCount, 0, 0, retained.WorkCount, 0);
		}
		string session = PeriodicDiscoveryPolicy.SearchSessionId(plan);
		DiscoveryWorkRequest[] roots = configuration.Queries.Select(query => DiscoverySourcePlanner.SearchWork(plan,
			new(query, PeriodicDiscoveryPolicy.QueryKey(query), DiscoveryBootstrapPolicy.Version,
				session, null, 0, configuration.PagesPerQuery), "{\"Method\":\"bootstrap_manual\"}")).ToArray();
		if (DiscoveryBootstrapPolicy.IsActive(configuration, clock.GetUtcNow().UtcDateTime) == false)
		{
			return new("expired", roots.Length, 0, 0, 0, roots.Length);
		}
		DiscoveryPlanStageResult result = await queue.StagePlanOnceAsync(plan, roots, cancellationToken);
		return new(result.Status switch
		{
			DiscoveryPlanStageStatus.Staged => "staged",
			DiscoveryPlanStageStatus.AlreadyStaged => "already_staged",
			_ => "expired"
		}, roots.Length, result.CreatedRoots, 0,
			result.Status == DiscoveryPlanStageStatus.AlreadyStaged ? roots.Length : 0,
			result.Status == DiscoveryPlanStageStatus.PlanExpired ? roots.Length : 0);
	}

	public async Task<DiscoveryStageResult> StageCurrentAsync(string sourceId,
		PeriodicDiscoveryConfiguration configuration, CancellationToken cancellationToken)
	{
		PeriodicDiscoveryPolicy.Validate(configuration);
		if (PeriodicDiscoveryPolicy.IsEnabled(sourceId, configuration) == false)
		{
			return new("disabled", 0, 0, 0, 0, 0);
		}
		DiscoveryWorkPlan plan = PeriodicDiscoveryPolicy.CreatePlan(sourceId, configuration, clock.GetUtcNow().UtcDateTime);
		if (await queue.ReadPlanStatusAsync(plan.PlanKey, cancellationToken) is { } retained)
		{
			return new(retained.WorkCount == 0 ? "already_staged_empty" : "already_staged",
				retained.WorkCount, 0, 0, retained.WorkCount, 0);
		}
		IReadOnlyList<DiscoveryWorkRequest> roots = sourceId switch
		{
			"roblox_search" => await SearchRootsAsync(plan, configuration, cancellationToken),
			"roblox_recommendations" => await RecommendationRootsAsync(plan, cancellationToken),
			"roblox_developer" => await CreatorRootsAsync(plan, cancellationToken),
			_ => throw new ArgumentException("Unsupported recurring source.", nameof(sourceId))
		};
		DiscoveryPlanStageResult result = await queue.StagePlanOnceAsync(plan, roots, cancellationToken);
		string status = result.Status switch
		{
			DiscoveryPlanStageStatus.Staged => roots.Count == 0 ? "no_retained_seeds" : "staged",
			DiscoveryPlanStageStatus.AlreadyStaged => "already_staged",
			_ => "plan_expired"
		};
		return new(status, roots.Count, result.CreatedRoots, 0,
			result.Status == DiscoveryPlanStageStatus.AlreadyStaged ? roots.Count : 0,
			result.Status == DiscoveryPlanStageStatus.PlanExpired ? roots.Count : 0);
	}

	private async Task<IReadOnlyList<DiscoveryWorkRequest>> SearchRootsAsync(DiscoveryWorkPlan plan,
		PeriodicDiscoveryConfiguration configuration, CancellationToken cancellationToken)
	{
		string session = PeriodicDiscoveryPolicy.SearchSessionId(plan);
		var roots = new List<DiscoveryWorkRequest>(PeriodicDiscoveryPolicy.MaximumSearchQueries);
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string query in PeriodicDiscoveryPolicy.NormalizeManualQueries(configuration.ManualSearchQueries))
		{
			seen.Add(query);
			roots.Add(DiscoverySourcePlanner.SearchWork(plan, new(query, PeriodicDiscoveryPolicy.QueryKey(query),
				PeriodicDiscoveryPolicy.Version + "-manual", session, null, 0, PeriodicDiscoveryPolicy.SearchPagesPerQuery),
				"{\"Method\":\"manual\"}"));
		}
		if (configuration.GeneratedSearchQueries > 0)
		{
			DiscoveryQueryGeneration generated = await queries.GenerateAsync(PeriodicDiscoveryPolicy.MaximumSearchQueries, cancellationToken);
			int remaining = configuration.GeneratedSearchQueries;
			foreach (GeneratedDiscoveryQuery term in generated.Queries)
			{
				if (term.Query.Any(char.IsControl))
				{
					continue;
				}
				string query = PeriodicDiscoveryPolicy.NormalizeQuery(term.Query);
				if (seen.Add(query) == false)
				{
					continue;
				}
				roots.Add(DiscoverySourcePlanner.SearchWork(plan, new(query, term.Key, term.GeneratorVersion,
					session, null, 0, PeriodicDiscoveryPolicy.SearchPagesPerQuery), JsonSerializer.Serialize(new
					{
						term.Method, term.Language, term.Lineage, term.AdditionalOriginsOmitted
					})));
				if (--remaining == 0)
				{
					break;
				}
			}
		}
		return roots;
	}

	private async Task<IReadOnlyList<DiscoveryWorkRequest>> RecommendationRootsAsync(
		DiscoveryWorkPlan plan, CancellationToken cancellationToken)
	{
		IReadOnlyList<long> seeds = await recommendationSeeds.ReadRecentUniverseIdsAsync(
			PeriodicDiscoveryPolicy.MaximumRecommendationSeeds, cancellationToken);
		if (seeds.Count > PeriodicDiscoveryPolicy.MaximumRecommendationSeeds)
		{
			throw new InvalidOperationException("Recommendation seed source exceeded its bounded contract.");
		}
		return seeds.Distinct().Select(id => DiscoverySourcePlanner.RecommendationWork(plan,
			new(id, null, 0, 1, PeriodicDiscoveryPolicy.MaximumRecommendationDepth), new(id, [id]), 0)).ToArray();
	}

	private async Task<IReadOnlyList<DiscoveryWorkRequest>> CreatorRootsAsync(DiscoveryWorkPlan plan,
		CancellationToken cancellationToken)
	{
		IReadOnlyList<DiscoveryCreatorSeed> seeds = await creatorSeeds.ReadTypedCreatorsAsync(
			PeriodicDiscoveryPolicy.MaximumCreatorSeeds, cancellationToken);
		if (seeds.Count > PeriodicDiscoveryPolicy.MaximumCreatorSeeds)
		{
			throw new InvalidOperationException("Creator seed source exceeded its bounded contract.");
		}
		return seeds.DistinctBy(seed => (seed.Kind, seed.CreatorId))
			.Select(seed => DiscoverySourcePlanner.CreatorWork(plan, seed)).ToArray();
	}
}
