using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Application.Discovery;

/// <summary>A finite, immutable crawl plan. Changing algorithm/context requires a new plan key.</summary>
public sealed record DiscoveryWorkPlan(
	string PlanKey, string SourceId, string PlanVersion, DateTime ExpiresAtUtc,
	int MaximumWorkItems, int MaximumPathsPerWork = 8);

/// <summary>One bounded HTTP page or recommendation node, never an unbounded provider crawl.</summary>
public sealed record DiscoveryWorkRequest(
	DiscoveryWorkPlan Plan, string WorkKey, string RouteKey, string RequestJson,
	string PathJson, int Depth, long? SeedUniverseId, int Priority = 0);

public enum DiscoveryEnqueueStatus
{
	Created, PathAdded, Duplicate, PlanFull, PathsFull, PlanExpired
}

public sealed record DiscoveryEnqueueResult(Guid WorkId, DiscoveryEnqueueStatus Status);

public enum DiscoveryPlanStageStatus
{
	Staged, AlreadyStaged, PlanExpired
}

public sealed record DiscoveryPlanStageResult(DiscoveryPlanStageStatus Status, int CreatedRoots);

public sealed record DiscoveryWorkLease(JobLease Job, DiscoveryWorkRequest Work);

/// <summary>Result of precisely one network page. A continuation is another durable work item.</summary>
public sealed record DiscoveryPageResult(
	IReadOnlyList<DiscoveryOrigin> Origins,
	IReadOnlyList<DiscoveryWorkRequest> Continuations,
	string Coverage, string? ReasonCode = null);

public sealed record DiscoveryCommitResult(bool Owned, int NewOrigins, int NewWorkItems, bool Truncated);

/// <summary>Budget policy must be supplied explicitly for each approved route + network scope.</summary>
public sealed record DiscoveryRouteBudget(
	string RouteKey, string ScopeKey, int RequestsPerWindow, TimeSpan Window, TimeSpan MinimumInterval);

public sealed record DiscoveryPermit(bool Granted, DateTime RetryAtUtc);

public interface IDiscoveryWorkQueue
{
	Task<DiscoveryEnqueueResult> EnqueueAsync(DiscoveryWorkRequest request, CancellationToken cancellationToken);
	/// <summary>Atomically freezes the first bounded root batch, including an empty batch. Later calls never resample it.</summary>
	Task<DiscoveryPlanStageResult> StagePlanOnceAsync(DiscoveryWorkPlan plan,
		IReadOnlyList<DiscoveryWorkRequest> roots, CancellationToken cancellationToken) =>
		Task.FromException<DiscoveryPlanStageResult>(new NotSupportedException("Atomic plan staging is not supported."));
	Task<DiscoveryWorkLease?> ClaimAsync(string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken);
	/// <summary>Strictly limit one-shot execution to the plan staged by the caller.</summary>
	Task<DiscoveryWorkLease?> ClaimPlanAsync(string planKey, string sourceId, string owner,
		TimeSpan leaseDuration, CancellationToken cancellationToken) =>
		Task.FromException<DiscoveryWorkLease?>(new NotSupportedException("Plan-scoped claims are not supported."));
	Task<DiscoveryCommitResult> CompletePageAsync(DiscoveryWorkLease lease, DiscoveryPageResult result, CancellationToken cancellationToken);
	/// <summary>Replays retained page continuations for late ancestry paths. Database-only; never makes HTTP requests.</summary>
	Task<int> ProcessPendingPathReplaysAsync(int maximumPaths, CancellationToken cancellationToken);
	Task<DiscoveryPermit> ReservePermitAsync(DiscoveryRouteBudget budget, CancellationToken cancellationToken);
	Task DeferRouteAsync(string routeKey, string scopeKey, TimeSpan retryAfter, CancellationToken cancellationToken);
	Task<DiscoveryPlanStatus?> ReadPlanStatusAsync(string planKey, CancellationToken cancellationToken);
}
