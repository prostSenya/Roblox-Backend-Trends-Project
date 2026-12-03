using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Worker;

/// <summary>
/// Manually activated bounded execution. Optional query generation reads retained metadata only; no scheduler or polling.
/// No other persisted discovery plan may be leased by this worker.
/// </summary>
public sealed class DiscoveryOneShotWorker(IServiceScopeFactory scopes, IConfiguration configuration,
	IHostApplicationLifetime lifetime, TimeProvider clock, ILogger<DiscoveryOneShotWorker> logger) : BackgroundService
{
	private const int SearchPages = 2;
	private const int RecommendationPages = 1;
	private const int MaximumCreatorSeeds = 2;
	private const int MaximumGraphSeeds = 2;
	private const int MaximumGraphPages = 6;
	private const int MaximumGraphDepth = 2;

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			string? rawSeed = configuration["Worker:DiscoveryOnce:RecommendationSeedUniverseId"];
			long seed = 0;
			if (rawSeed is not null && (!long.TryParse(rawSeed, out seed) || seed <= 0))
			{
				throw new InvalidOperationException("RecommendationSeedUniverseId must be a positive long.");
			}

			bool graphEnabled = configuration.GetValue<bool>("Worker:DiscoveryOnce:EnableRecommendationGraph");
			int graphCatalogSeeds = configuration.GetValue("Worker:DiscoveryOnce:RecommendationGraphSeedsFromCatalog", 0);
			int graphDepth = configuration.GetValue("Worker:DiscoveryOnce:RecommendationGraphDepth", 1);
			int graphPages = configuration.GetValue("Worker:DiscoveryOnce:RecommendationGraphMaxPages", MaximumGraphPages);
			if (graphCatalogSeeds is < 0 or > MaximumGraphSeeds || graphDepth is < 0 or > MaximumGraphDepth
				|| graphPages is < 1 or > MaximumGraphPages)
				throw new InvalidOperationException("Recommendation graph bounds: catalog seeds 0..2, depth 0..2, pages 1..6.");
			if (graphCatalogSeeds > 0 && !graphEnabled)
				throw new InvalidOperationException("RecommendationGraphSeedsFromCatalog requires EnableRecommendationGraph=true.");
			int creatorLimit = configuration.GetValue("Worker:DiscoveryOnce:CreatorsFromCatalog", 0);
			if (creatorLimit is < 0 or > MaximumCreatorSeeds)
				throw new InvalidOperationException("CreatorsFromCatalog must be between 0 and 2.");
			if (creatorLimit > 0 && !configuration.GetValue<bool>("Worker:DiscoveryOnce:EnableDeveloperSource"))
				throw new InvalidOperationException("Developer Discovery requires a separate explicit EnableDeveloperSource opt-in.");
			IReadOnlyList<OneShotSearchQuery> queries;
			IReadOnlyList<DiscoveryCreatorSeed> creators;
			IReadOnlyList<long> graphRoots;
			await using (var scope = scopes.CreateAsyncScope())
			{
				queries = await DiscoveryOneShotQueryBatch.SelectAsync(configuration,
					scope.ServiceProvider.GetRequiredService<DiscoveryQueryGenerator>(), stoppingToken);
				creators = creatorLimit == 0 ? [] : await scope.ServiceProvider
					.GetRequiredService<IDiscoveryCreatorSeedSource>()
					.ReadTypedCreatorsAsync(creatorLimit, stoppingToken);
				var graphSeeds = new List<long>(MaximumGraphSeeds);
				if (graphEnabled && seed > 0) graphSeeds.Add(seed);
				if (graphEnabled && graphCatalogSeeds > 0)
				{
					IReadOnlyList<long> recent = await scope.ServiceProvider
						.GetRequiredService<IDiscoveryRecommendationSeedSource>()
						.ReadRecentUniverseIdsAsync(MaximumGraphSeeds, stoppingToken);
					foreach (long id in recent)
					{
						if (id <= 0 || graphSeeds.Contains(id)) continue;
						graphSeeds.Add(id);
						if (graphSeeds.Count >= MaximumGraphSeeds || graphSeeds.Count >= graphCatalogSeeds + (seed > 0 ? 1 : 0)) break;
					}
				}
				graphRoots = graphSeeds;
			}
			if (graphEnabled && graphRoots.Count == 0)
				throw new InvalidOperationException("Recommendation graph requires a seed UniverseId or retained catalog seeds.");
			if (graphEnabled && graphPages < graphRoots.Count)
				throw new InvalidOperationException("RecommendationGraphMaxPages must cover every selected root seed.");
			if (queries.Count == 0 && seed == 0 && creatorLimit == 0 && graphRoots.Count == 0)
			{
				throw new InvalidOperationException(
					"Supply Search queries, a RecommendationSeedUniverseId, or CreatorsFromCatalog.");
			}

			DateTime now = clock.GetUtcNow().UtcDateTime;
			if (queries.Count > 0)
			{
				string planKey = "task58-search-" + Guid.NewGuid().ToString("N");
				int maximumWork = queries.Count * SearchPages;
				var plan = new DiscoveryWorkPlan(planKey, "roblox_search",
					DiscoverySourcePlanner.SearchVersion, now.AddHours(1), maximumWork);
				var requests = new List<DiscoveryWorkRequest>(queries.Count);
				foreach (OneShotSearchQuery term in queries)
				{
					var payload = new SearchDiscoveryPayload(term.Query, term.Key,
						term.GeneratorVersion, Guid.NewGuid().ToString("D"), null, 0, SearchPages);
					requests.Add(DiscoverySourcePlanner.SearchWork(plan, payload, term.PathJson));
				}
				logger.LogInformation("Prepared {Count} bounded Search queries: {Queries}",
					queries.Count, string.Join(" | ", queries.Select(term => term.Query)));
				await RunPlanAsync(requests, maximumWork, stoppingToken);
			}
			if (graphEnabled)
			{
				var graphPlan = new DiscoveryWorkPlan("task58-graph-" + Guid.NewGuid().ToString("N"),
					"roblox_recommendations", DiscoverySourcePlanner.RecommendationsGraphVersion,
					now.AddHours(1), graphPages);
				var roots = graphRoots.Select(id => DiscoverySourcePlanner.RecommendationWork(graphPlan,
					new RecommendationDiscoveryPayload(id, null, 0, RecommendationPages, graphDepth),
					new RecommendationDiscoveryPath(id, [id]), 0)).ToArray();
				logger.LogInformation("Bounded recommendation graph: {Roots} seeds, depth {Depth}, at most {Pages} GETs, no recommendation pagination",
					string.Join(",", graphRoots), graphDepth, graphPages);
				await RunPlanAsync(roots, graphPages, stoppingToken);
			}
			else if (seed > 0)
			{
				string planKey = "task58-recommendation-" + Guid.NewGuid().ToString("N");
				var plan = new DiscoveryWorkPlan(planKey, "roblox_recommendations",
					DiscoverySourcePlanner.RecommendationsVersion, now.AddHours(1), RecommendationPages);
				var payload = new RecommendationDiscoveryPayload(seed, null, 0, RecommendationPages, 0);
				var path = new RecommendationDiscoveryPath(seed, [seed]);
				DiscoveryWorkRequest work = DiscoverySourcePlanner.RecommendationWork(plan, payload, path, 0);
				await RunPlanAsync([work], RecommendationPages, stoppingToken);
			}
			if (creatorLimit > 0)
			{
				if (creators.Count == 0)
					logger.LogInformation("No explicitly typed retained creator seeds; no developer requests staged.");
				else
				{
					var plan = new DiscoveryWorkPlan("task58-creator-" + Guid.NewGuid().ToString("N"),
						"roblox_developer", "roblox-developer-verified-v1", now.AddHours(1), creators.Count);
					var works = creators.Select(creator => DiscoverySourcePlanner.CreatorWork(plan, creator)).ToArray();
					await RunPlanAsync(works, creators.Count, stoppingToken);
				}
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			logger.LogInformation("One-shot Discovery was cancelled; the durable lease may be recovered.");
		}
		catch (Exception exception)
		{
			logger.LogError(exception, "Task 58 one-shot Discovery stopped with an error.");
			Environment.ExitCode = 1;
		}
		finally
		{
			lifetime.StopApplication();
		}
	}

	private async Task RunPlanAsync(IReadOnlyList<DiscoveryWorkRequest> initialWorks, int maxPages,
		CancellationToken cancellationToken)
	{
		if (initialWorks.Count == 0) throw new ArgumentException("Empty one-shot batch.", nameof(initialWorks));
		DiscoveryWorkPlan plan = initialWorks[0].Plan;
		if (initialWorks.Any(work => work.Plan != plan) || maxPages is < 1 or > 6)
			throw new ArgumentException("Invalid one-shot work bounds.");
		var owner = $"task58:{Environment.ProcessId}:{Guid.NewGuid():N}";
		await using (var scope = scopes.CreateAsyncScope())
		{
			var queue = scope.ServiceProvider.GetRequiredService<IDiscoveryWorkQueue>();
			foreach (DiscoveryWorkRequest initial in initialWorks)
			{
				DiscoveryEnqueueResult staged = await queue.EnqueueAsync(initial, cancellationToken);
				if (staged.Status != DiscoveryEnqueueStatus.Created)
					throw new InvalidOperationException($"Unable to stage new plan: {staged.Status}");
			}
		}
		logger.LogInformation("Task 58 plan {PlanKey} staged ({Source}); {Roots} roots, at most {Pages} work pages",
			plan.PlanKey, plan.SourceId, initialWorks.Count, maxPages);
		var uniqueWithinRun = new HashSet<long>();
		int pagesCompleted = 0;
		int duplicateOccurrences = 0;
		int notRetainedAtRead = 0;
		var uniqueNotRetainedAtRead = new HashSet<long>();
		int newOriginRecords = 0;
		int newJobs = 0;

		for (int pageIndex = 0; pageIndex < maxPages; pageIndex++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			await using var scope = scopes.CreateAsyncScope();
			IServiceProvider services = scope.ServiceProvider;
			var frontier = services.GetRequiredService<IDiscoveryWorkQueue>();
			DiscoveryWorkLease? lease = await frontier.ClaimPlanAsync(plan.PlanKey,
				plan.SourceId, owner, TimeSpan.FromMinutes(2), cancellationToken);
			if (lease is null)
			{
				logger.LogInformation("No immediately claimable page for {Plan}; stopping", plan.PlanKey);
				break;
			}
			try
			{
				DiscoveryPageResult response = lease.Work.Plan.SourceId == "roblox_developer"
					? await services.GetRequiredService<RobloxCreatorGamesLivePageClient>()
						.FetchAsync(lease.Work, cancellationToken)
					: await services.GetRequiredService<RobloxDiscoveryLivePageClient>()
						.FetchAsync(lease.Work, cancellationToken);
				long[] ids = response.Origins.Select(origin => origin.UniverseId).Distinct().ToArray();
				IReadOnlySet<long> existing = await services.GetRequiredService<IDiscoveryCatalogOverlapReader>()
					.ReadKnownUniverseIdsAsync(ids, cancellationToken);
				DiscoveryCommitResult result = await frontier.CompletePageAsync(lease, response, cancellationToken);
				if (!result.Owned)
				{
					throw new InvalidOperationException("The discovery lease expired before commit.");
				}
				int repeated = ids.Count(id => !uniqueWithinRun.Add(id));
				duplicateOccurrences += repeated;
				int novel = ids.Count(id => !existing.Contains(id));
				foreach (long id in ids)
				{
					if (!existing.Contains(id)) uniqueNotRetainedAtRead.Add(id);
				}
				notRetainedAtRead += novel;
				newOriginRecords += result.NewOrigins;
				newJobs += result.NewWorkItems;
				pagesCompleted++;
				string query = lease.Work.Plan.SourceId switch
				{
					"roblox_search" => JsonSerializer.Deserialize<SearchDiscoveryPayload>(lease.Work.RequestJson)?.Query ?? "unknown",
					"roblox_developer" => "creator:" + JsonSerializer.Deserialize<CreatorDiscoveryPayload>(lease.Work.RequestJson)?.Seed.CreatorId,
					"roblox_recommendations" => $"node:{JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(lease.Work.RequestJson)?.UniverseId}/root:{lease.Work.SeedUniverseId}/depth:{lease.Work.Depth}",
					_ => $"seed:{lease.Work.SeedUniverseId}"
				};
				logger.LogInformation(
					"Discovery page {Page} [{Query}]: IDs {Total}, repeated in this batch {Repeated}, already retained {Existing}, not retained at read {Novel}, stored origins {Origins}, new jobs {Jobs}, coverage {Coverage}/{Reason}",
					pageIndex + 1, query, ids.Length, repeated, existing.Count, novel,
					result.NewOrigins, result.NewWorkItems, response.Coverage, response.ReasonCode ?? "none");
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception exception)
			{
				if (exception is RobloxSharedBudgetDeferredException { ReasonCode: "shared_rate_limited" } localWait
					&& LocalQuotaDeferral.TryGetRetryAt(localWait.ReasonCode, localWait.RetryAtUtc,
						clock.GetUtcNow().UtcDateTime, out DateTime deferredUntil))
				{
					bool owned = await services.GetRequiredService<IJobQueue>().DeferAsync(lease.Job.JobId,
						lease.Job.LeaseToken, localWait.ReasonCode, deferredUntil, cancellationToken);
					logger.LogInformation("Plan {Plan} awaits a local permit until {RetryAtUtc}; ownership {Owned}",
						plan.PlanKey, deferredUntil, owned);
					break;
				}
				bool retryable = exception is RobloxSharedBudgetDeferredException or HttpRequestException
					|| exception is DiscoveryLiveHttpException http && http.StatusCode is >= 500;
				string reason = exception switch
				{
					RobloxSharedBudgetDeferredException => "discovery_budget_deferred",
					DiscoverySourceContractException => "discovery_invalid_contract",
					DiscoveryLiveHttpException => "discovery_http_error",
					OperationCanceledException => "discovery_timeout",
					HttpRequestException => "discovery_network_error",
					_ => "discovery_execution_failed"
				};
				TimeSpan retryDelay = TimeSpan.FromMinutes(2);
				if (exception is RobloxSharedBudgetDeferredException { RetryAtUtc: { } retryAt })
				{
					TimeSpan providerDelay = retryAt - clock.GetUtcNow().UtcDateTime;
					if (providerDelay > TimeSpan.FromDays(1))
					{
						retryable = false;
						reason = "source_retry_after_exceeds_job_budget";
					}
					else if (providerDelay > retryDelay) retryDelay = providerDelay;
				}
				await services.GetRequiredService<IJobQueue>().FailOrRetryAsync(lease.Job.JobId,
					lease.Job.LeaseToken, reason, retryable, retryDelay, cancellationToken);
				logger.LogWarning(exception, "Stopped plan {Plan} at page {Page}: {Reason}",
					plan.PlanKey, pageIndex + 1, reason);
				break;
			}
		}
		DiscoveryPlanStatus? status;
		await using (var scope = scopes.CreateAsyncScope())
		{
			status = await scope.ServiceProvider.GetRequiredService<IDiscoveryWorkQueue>()
				.ReadPlanStatusAsync(plan.PlanKey, cancellationToken);
		}
		logger.LogInformation(
			"Task 58 plan {PlanKey} finished: HTTP pages {Pages}/{Limit}, unique UniverseIds {Unique}, repeated occurrences {Repeated}, not retained at each read {NovelOccurrences}, distinct not retained {NovelUnique}, new origins {NewOrigins}, new frontier jobs {NewJobs}, pending {Pending}, partial {Partial}",
			plan.PlanKey, pagesCompleted, maxPages, uniqueWithinRun.Count, duplicateOccurrences,
			notRetainedAtRead, uniqueNotRetainedAtRead.Count, newOriginRecords, newJobs,
			status?.Pending, status?.Partial);
	}
}
