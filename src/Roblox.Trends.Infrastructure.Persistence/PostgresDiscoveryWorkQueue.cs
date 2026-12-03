using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Bounded source-neutral frontier. New provider workers are deliberately NOT registered until
/// source access and payload schemas have passed Task 26 acceptance.
/// </summary>
public sealed class PostgresDiscoveryWorkQueue(TrendsDbContext db, IJobQueue jobs, IDiscoveryCatalog catalog) : IDiscoveryWorkQueue
{
	private const int MaximumPageResults = 100;
	private const int MaximumContinuations = 16;
	private const int MaximumSerializedPageBytes = 2_000_000;

	public async Task<DiscoveryEnqueueResult> EnqueueAsync(DiscoveryWorkRequest request, CancellationToken cancellationToken)
	{
		DiscoveryWorkIdentity.Validate(request);
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		DiscoveryEnqueueResult result = await EnqueueCoreAsync(request, cancellationToken);
		await transaction.CommitAsync(cancellationToken);
		return result;
	}

	public async Task<DiscoveryPlanStageResult> StagePlanOnceAsync(DiscoveryWorkPlan plan,
		IReadOnlyList<DiscoveryWorkRequest> roots, CancellationToken cancellationToken)
	{
		DiscoveryWorkIdentity.Validate(plan);
		ArgumentNullException.ThrowIfNull(roots);
		if (roots.Count > 100 || roots.Any(root => root.Plan != plan)
			|| roots.Select(root => root.WorkKey).Distinct(StringComparer.Ordinal).Count() > plan.MaximumWorkItems)
		{
			throw new ArgumentException("Invalid bounded root batch.", nameof(roots));
		}
		foreach (DiscoveryWorkRequest root in roots)
		{
			DiscoveryWorkIdentity.Validate(root);
		}
		if (plan.ExpiresAtUtc <= db.RetentionNowUtc || plan.ExpiresAtUtc > db.RetentionNowUtc.AddDays(45).AddMilliseconds(-10))
		{
			return new(DiscoveryPlanStageStatus.PlanExpired, 0);
		}

		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		// Every initial batch for the same occurrence uses one lock before any plan/job row.
		// Existing enqueue and completion paths keep their plan -> job -> work lock order.
		await using (var identity = await PostgresCommands.CreateAsync(db,
			"SELECT pg_advisory_xact_lock(hashtextextended(@key, 83))", cancellationToken, ("key", plan.PlanKey)))
		{
			await identity.ExecuteNonQueryAsync(cancellationToken);
		}
		await using (var existing = await PostgresCommands.CreateAsync(db, """
			SELECT source_id, plan_version, max_work, max_paths, expires_at_utc
			FROM discovery_work_plans WHERE plan_key=@key FOR UPDATE
			""", cancellationToken, ("key", plan.PlanKey)))
		await using (var reader = await existing.ExecuteReaderAsync(cancellationToken))
		{
			if (await reader.ReadAsync(cancellationToken))
			{
				if (reader.GetString(0) != plan.SourceId || reader.GetString(1) != plan.PlanVersion
					|| reader.GetInt32(2) != plan.MaximumWorkItems || reader.GetInt32(3) != plan.MaximumPathsPerWork
					|| Math.Abs((reader.GetDateTime(4) - plan.ExpiresAtUtc).Ticks) > 10)
				{
					throw new InvalidOperationException("An occurrence key must never be reused with different policy.");
				}
				return new(DiscoveryPlanStageStatus.AlreadyStaged, 0);
			}
		}
		await using (var insert = await PostgresCommands.CreateAsync(db, """
			INSERT INTO discovery_work_plans(plan_key,source_id,plan_version,max_work,max_paths,work_count,persisted_at_utc,expires_at_utc)
			VALUES (@key,@source,@version,@max,@paths,0,clock_timestamp(),@expiry)
			""", cancellationToken, ("key", plan.PlanKey), ("source", plan.SourceId),
			("version", plan.PlanVersion), ("max", plan.MaximumWorkItems),
			("paths", plan.MaximumPathsPerWork), ("expiry", plan.ExpiresAtUtc)))
		{
			await insert.ExecuteNonQueryAsync(cancellationToken);
		}
		int created = 0;
		foreach (DiscoveryWorkRequest root in roots)
		{
			DiscoveryEnqueueResult result = await EnqueueCoreAsync(root, cancellationToken);
			if (result.Status == DiscoveryEnqueueStatus.Created)
			{
				created++;
			}
			else if (result.Status is not (DiscoveryEnqueueStatus.PathAdded or DiscoveryEnqueueStatus.Duplicate))
			{
				throw new InvalidOperationException("An atomic root batch could not be staged completely.");
			}
		}
		await transaction.CommitAsync(cancellationToken);
		return new(DiscoveryPlanStageStatus.Staged, created);
	}

	public async Task<DiscoveryWorkLease?> ClaimAsync(string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken)
	{
		string[] jobTypes = sourceId is null ? ["discovery_search", "discovery_recommendations"] : [JobType(sourceId)];
		JobLease? lease = await jobs.ClaimAsync(jobTypes, sourceId, owner, leaseDuration, cancellationToken);
		if (lease is null) return null;
		DiscoveryWorkRequest? request = JsonSerializer.Deserialize<DiscoveryWorkRequest>(lease.PayloadJson);
		if (request is null || DiscoveryWorkIdentity.WorkId(request) != lease.JobId)
			throw new InvalidOperationException("Discovery job payload identity mismatch.");
		if (request.Plan.ExpiresAtUtc <= db.RetentionNowUtc)
		{
			await jobs.FailOrRetryAsync(lease.JobId, lease.LeaseToken, "expired_plan", false, TimeSpan.Zero, cancellationToken);
			return null;
		}
		return new DiscoveryWorkLease(lease, request);
	}


	public async Task<DiscoveryWorkLease?> ClaimPlanAsync(string planKey, string sourceId, string owner,
		TimeSpan leaseDuration, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(planKey) || planKey.Length > 128 ||
			sourceId is not ("roblox_search" or "roblox_recommendations" or "roblox_developer"))
		{
			throw new ArgumentException("Invalid discovery plan identity.");
		}
		// Selection only considers work belonging to this exact finite plan. Even if another
		// discovery plan is pending, the one-shot runner cannot lease its work.
		var candidates = new List<Guid>();
		await using (var command = await PostgresCommands.CreateAsync(db, """
			SELECT i.work_id FROM discovery_work_items i JOIN jobs j ON j.job_id=i.work_id
			WHERE i.plan_key=@plan AND i.source_id=@source AND i.status='pending'
			    AND i.expires_at_utc > clock_timestamp() AND j.expires_at_utc > clock_timestamp()
			    AND j.attempt_count < j.max_attempts
			    AND ((j.status='queued' AND j.available_at_utc <= clock_timestamp())
			      OR (j.status='running' AND j.lease_until_utc <= clock_timestamp()))
			ORDER BY j.available_at_utc, i.work_id LIMIT 8
			""", cancellationToken, ("plan", planKey), ("source", sourceId)))
		await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
		{
			while (await reader.ReadAsync(cancellationToken))
			{
				candidates.Add(reader.GetGuid(0));
			}
		}
		foreach (Guid id in candidates)
		{
			JobLease? lease = await jobs.ClaimSpecificAsync(id, JobType(sourceId), sourceId,
				owner, leaseDuration, cancellationToken);
			if (lease is null)
			{
				continue;
			}
			DiscoveryWorkRequest? work = JsonSerializer.Deserialize<DiscoveryWorkRequest>(lease.PayloadJson);
			if (work is null || work.Plan.PlanKey != planKey || work.Plan.SourceId != sourceId ||
				DiscoveryWorkIdentity.WorkId(work) != lease.JobId)
			{
				throw new InvalidOperationException("Discovery plan-scoped payload identity mismatch.");
			}
			return new DiscoveryWorkLease(lease, work);
		}
		return null;
	}

	/// <summary>
	/// Fences a leased page, indexes ALL retained paths, publishes continuations and completes
	/// its job in one PostgreSQL transaction. A failed commit leaves the lease replayable.
	/// </summary>
	public async Task<DiscoveryCommitResult> CompletePageAsync(DiscoveryWorkLease lease, DiscoveryPageResult result, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(lease);
		ArgumentNullException.ThrowIfNull(result);
		DiscoveryWorkIdentity.Validate(lease.Work);
		if (result.Origins.Count > MaximumPageResults || result.Continuations.Count > MaximumContinuations
			|| result.Coverage is not ("complete" or "partial" or "unknown")
			|| result.ReasonCode?.Length > 128 || result.Origins.Any(x => x.SourceId != lease.Work.Plan.SourceId
			|| x.WorkId is not null && x.WorkId != lease.Job.JobId))
			throw new ArgumentException("Invalid bounded discovery page.", nameof(result));
		string raw = JsonSerializer.Serialize(result.Origins);
		if (System.Text.Encoding.UTF8.GetByteCount(raw) > MaximumSerializedPageBytes)
			throw new ArgumentException("Page result exceeds the persisted size bound.", nameof(result));
		foreach (DiscoveryWorkRequest next in result.Continuations)
		{
			DiscoveryWorkIdentity.Validate(next);
			if (next.Plan != lease.Work.Plan || next.Depth < lease.Work.Depth || next.Depth > lease.Work.Depth + 1)
				throw new ArgumentException("Continuation must be within the same finite plan.", nameof(result));
		}

		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		// Same lock order as enqueue: plan -> job -> work. Never wait for plan while holding work.
		await using (var plan = await PostgresCommands.CreateAsync(db, "SELECT plan_key FROM discovery_work_plans WHERE plan_key = @plan FOR UPDATE",
			cancellationToken, ("plan", lease.Work.Plan.PlanKey)))
		{
			if (await plan.ExecuteScalarAsync(cancellationToken) is not string) return new(false, 0, 0, false);
		}
		if (await JobFence.LockAsync(db, lease.Job.JobId, lease.Job.LeaseToken, cancellationToken) == false)
			return new(false, 0, 0, false);
		await using (var work = await PostgresCommands.CreateAsync(db, """
			SELECT status FROM discovery_work_items WHERE work_id = @work AND expires_at_utc > clock_timestamp() FOR UPDATE
			""", cancellationToken, ("work", lease.Job.JobId)))
		{
			if (await work.ExecuteScalarAsync(cancellationToken) is not string status || status != "pending")
				return new(false, 0, 0, false);
		}

		var paths = await ReadPathsAsync(lease.Job.JobId, cancellationToken);
		int added = await MaterializePathsAsync(result.Origins, paths, lease.Job.JobId,
			OriginSourceExpiry(lease.Work.Plan), cancellationToken);
		int created = 0;
		bool truncated = false;
		// The network page is shared by every ancestry path. Reproject each continuation
		// independently; an ancestor cycle on one root must not hide another root's edge.
		foreach (var path in paths)
		{
			truncated |= DiscoveryPathContinuationProjector.HitsBranchLimit(
				lease.Work, result.Origins, path.Path, path.Depth);
			foreach (DiscoveryWorkRequest next in DiscoveryPathContinuationProjector.Project(
				lease.Work, result.Origins, result.Continuations, path.Path, path.Seed, path.Depth))
			{
				DiscoveryEnqueueResult enqueue = await EnqueueCoreAsync(next, cancellationToken);
				if (enqueue.Status == DiscoveryEnqueueStatus.Created) created++;
				if (enqueue.Status is DiscoveryEnqueueStatus.PlanFull or DiscoveryEnqueueStatus.PathsFull or DiscoveryEnqueueStatus.PlanExpired)
					truncated = true;
			}
			await MarkPathPropagatedAsync(lease.Job.JobId, path.Key, cancellationToken);
		}
		string statusValue = result.Coverage == "complete" && !truncated ? "completed" : "partial";
		string? reason = truncated ? "frontier_bound_reached" : result.ReasonCode;
		await using (var save = await PostgresCommands.CreateAsync(db, """
			UPDATE discovery_work_items SET status = @status, reason_code = @reason,
			    base_results_json = @results::jsonb, base_continuations_json = @next::jsonb,
			    result_count = @count
			WHERE work_id = @work AND status = 'pending' AND expires_at_utc > clock_timestamp()
			""", cancellationToken, ("status", statusValue), ("reason", reason),
			("results", raw), ("next", JsonSerializer.Serialize(result.Continuations)),
			("count", result.Origins.Count), ("work", lease.Job.JobId)))
		{
			if (await save.ExecuteNonQueryAsync(cancellationToken) != 1)
				throw new InvalidOperationException("A fenced frontier completion was lost.");
		}
		if (!await jobs.CompleteAsync(lease.Job.JobId, lease.Job.LeaseToken, null, cancellationToken))
			throw new InvalidOperationException("Job lease expired during frontier commit.");
		await transaction.CommitAsync(cancellationToken);
		return new(true, added, created, truncated);
	}


	/// <summary>
	/// Database-only late ancestry catch-up. A completed node is never refetched.
	/// Each processed path is checkpointed transactionally with all child paths;
	/// a crash safely leaves it pending for the next invocation.
	/// </summary>
	public async Task<int> ProcessPendingPathReplaysAsync(int maximumPaths, CancellationToken cancellationToken)
	{
		if (maximumPaths is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(maximumPaths));
		var candidates = new List<(string Plan, Guid Work, string Path)>();
		await using (var query = await PostgresCommands.CreateAsync(db, """
			SELECT i.plan_key, i.work_id, p.path_key
			FROM discovery_work_paths p JOIN discovery_work_items i ON i.work_id = p.work_id
			JOIN discovery_work_plans plan ON plan.plan_key = i.plan_key
			WHERE p.propagated_at_utc IS NULL AND i.status IN ('completed','partial')
			    AND i.base_results_json IS NOT NULL AND i.base_continuations_json IS NOT NULL
			    AND p.expires_at_utc > clock_timestamp() AND i.expires_at_utc > clock_timestamp()
			    AND plan.expires_at_utc > clock_timestamp()
			ORDER BY i.plan_key, i.work_id, p.path_key LIMIT @maximum
			""", cancellationToken, ("maximum", maximumPaths)))
		await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
		{
			while (await reader.ReadAsync(cancellationToken))
				candidates.Add((reader.GetString(0), reader.GetGuid(1), reader.GetString(2)));
		}
		int processed = 0;
		foreach (var candidate in candidates)
		{
			await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
			// EnqueueCore acquires the same plan first: never lock work before plan.
			await using (var lockPlan = await PostgresCommands.CreateAsync(db,
				"SELECT plan_key FROM discovery_work_plans WHERE plan_key=@plan AND expires_at_utc > clock_timestamp() FOR UPDATE SKIP LOCKED",
				cancellationToken, ("plan", candidate.Plan)))
			{
				if (await lockPlan.ExecuteScalarAsync(cancellationToken) is not string) continue;
			}
			DiscoveryWorkRequest original;
			List<DiscoveryOrigin> origins;
			List<DiscoveryWorkRequest> continuations;
			await using (var work = await PostgresCommands.CreateAsync(db, """
				SELECT request_json::text, base_results_json::text, base_continuations_json::text
				FROM discovery_work_items WHERE work_id=@work AND status IN ('completed','partial')
				    AND expires_at_utc > clock_timestamp() FOR UPDATE SKIP LOCKED
				""", cancellationToken, ("work", candidate.Work)))
			await using (var reader = await work.ExecuteReaderAsync(cancellationToken))
			{
				if (!await reader.ReadAsync(cancellationToken)) continue;
				original = JsonSerializer.Deserialize<DiscoveryWorkRequest>(reader.GetString(0))!;
				origins = JsonSerializer.Deserialize<List<DiscoveryOrigin>>(reader.GetString(1)) ?? [];
				continuations = JsonSerializer.Deserialize<List<DiscoveryWorkRequest>>(reader.GetString(2)) ?? [];
			}
			string pathJson;
			long? seed;
			int depth;
			await using (var path = await PostgresCommands.CreateAsync(db, """
				SELECT path_json::text, seed_universe_id, depth
				FROM discovery_work_paths
				WHERE work_id=@work AND path_key=@path AND propagated_at_utc IS NULL
				    AND expires_at_utc > clock_timestamp() FOR UPDATE SKIP LOCKED
				""", cancellationToken, ("work", candidate.Work), ("path", candidate.Path)))
			await using (var reader = await path.ExecuteReaderAsync(cancellationToken))
			{
				if (!await reader.ReadAsync(cancellationToken)) continue;
				pathJson = reader.GetString(0);
				seed = reader.IsDBNull(1) ? null : reader.GetInt64(1);
				depth = reader.GetInt32(2);
			}
			bool truncated = DiscoveryPathContinuationProjector.HitsBranchLimit(
				original, origins, pathJson, depth);
			foreach (DiscoveryWorkRequest next in DiscoveryPathContinuationProjector.Project(
				original, origins, continuations, pathJson, seed, depth))
			{
				DiscoveryEnqueueStatus status = (await EnqueueCoreAsync(next, cancellationToken)).Status;
				if (status is DiscoveryEnqueueStatus.PlanFull or DiscoveryEnqueueStatus.PathsFull or DiscoveryEnqueueStatus.PlanExpired)
					truncated = true;
			}
			if (truncated)
			{
				await using var downgrade = await PostgresCommands.CreateAsync(db, """
					UPDATE discovery_work_items SET status='partial', reason_code='frontier_bound_reached'
					WHERE work_id=@work AND status IN ('completed','partial')
					""", cancellationToken, ("work", candidate.Work));
				await downgrade.ExecuteNonQueryAsync(cancellationToken);
			}
			await MarkPathPropagatedAsync(candidate.Work, candidate.Path, cancellationToken);
			await transaction.CommitAsync(cancellationToken);
			processed++;
		}
		return processed;
	}

	private async Task MarkPathPropagatedAsync(Guid workId, string pathKey, CancellationToken cancellationToken)
	{
		await using var update = await PostgresCommands.CreateAsync(db, """
			UPDATE discovery_work_paths SET propagated_at_utc = clock_timestamp()
			WHERE work_id=@work AND path_key=@path AND propagated_at_utc IS NULL
			""", cancellationToken, ("work", workId), ("path", pathKey));
		await update.ExecuteNonQueryAsync(cancellationToken);
	}

	public async Task<DiscoveryPermit> ReservePermitAsync(DiscoveryRouteBudget budget, CancellationToken cancellationToken)
	{
		ValidateBudget(budget);
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		await using (var cleanup = await PostgresCommands.CreateAsync(db, """
			DELETE FROM discovery_route_budgets WHERE route_key = @route AND scope_key = @scope
			    AND expires_at_utc <= clock_timestamp()
			""", cancellationToken, ("route", budget.RouteKey), ("scope", budget.ScopeKey)))
			await cleanup.ExecuteNonQueryAsync(cancellationToken);
		await using (var insert = await PostgresCommands.CreateAsync(db, """
			INSERT INTO discovery_route_budgets(route_key,scope_key,window_started_at_utc,consumed,
			    next_allowed_at_utc,cooldown_until_utc,persisted_at_utc,expires_at_utc)
			VALUES (@route,@scope,clock_timestamp(),0,clock_timestamp(),clock_timestamp(),
			    statement_timestamp(),statement_timestamp()+INTERVAL '1080 hours')
			ON CONFLICT (route_key,scope_key) DO NOTHING
			""", cancellationToken, ("route", budget.RouteKey), ("scope", budget.ScopeKey)))
			await insert.ExecuteNonQueryAsync(cancellationToken);
		DateTime started, next, cooldown, now;
		int consumed;
		await using (var query = await PostgresCommands.CreateAsync(db, """
			SELECT window_started_at_utc, consumed, next_allowed_at_utc, cooldown_until_utc, clock_timestamp()
			FROM discovery_route_budgets WHERE route_key=@route AND scope_key=@scope FOR UPDATE
			""", cancellationToken, ("route", budget.RouteKey), ("scope", budget.ScopeKey)))
		await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
		{
			if (!await reader.ReadAsync(cancellationToken))
				throw new InvalidOperationException("Shared quota state unavailable.");
			started = reader.GetDateTime(0); consumed = reader.GetInt32(1);
			next = reader.GetDateTime(2); cooldown = reader.GetDateTime(3); now = reader.GetDateTime(4);
		}
		bool newWindow = started + budget.Window <= now;
		DateTime effectiveStart = newWindow ? now : started;
		int effectiveCount = newWindow ? 0 : consumed;
		DateTime retryAt = new[] { now, next, cooldown,
			effectiveCount >= budget.RequestsPerWindow ? effectiveStart + budget.Window : now }.Max();
		if (retryAt > now)
		{
			await transaction.CommitAsync(cancellationToken);
			return new(false, retryAt);
		}
		await using (var update = await PostgresCommands.CreateAsync(db, """
			UPDATE discovery_route_budgets
			SET window_started_at_utc=@started, consumed=@count,
			    next_allowed_at_utc=@next
			WHERE route_key=@route AND scope_key=@scope
			""", cancellationToken, ("started", effectiveStart), ("count", effectiveCount+1),
			("next", now + budget.MinimumInterval), ("route", budget.RouteKey), ("scope", budget.ScopeKey)))
			await update.ExecuteNonQueryAsync(cancellationToken);
		await transaction.CommitAsync(cancellationToken);
		return new(true, now);
	}

	public async Task DeferRouteAsync(string routeKey, string scopeKey, TimeSpan retryAfter, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(routeKey) || routeKey.Length > 128 ||
			string.IsNullOrWhiteSpace(scopeKey) || scopeKey.Length > 128 ||
			retryAfter < TimeSpan.Zero || retryAfter > TimeSpan.FromDays(1))
			throw new ArgumentOutOfRangeException(nameof(retryAfter));
		await using var command = await PostgresCommands.CreateAsync(db, """
			UPDATE discovery_route_budgets
			SET cooldown_until_utc = GREATEST(cooldown_until_utc, clock_timestamp()+@delay)
			WHERE route_key=@route AND scope_key=@scope AND expires_at_utc > clock_timestamp()
			""", cancellationToken, ("delay", retryAfter), ("route", routeKey), ("scope", scopeKey));
		if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
			throw new InvalidOperationException("A route must be initialized via ReservePermit before applying Retry-After.");
	}

	public async Task<DiscoveryPlanStatus?> ReadPlanStatusAsync(string planKey, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(planKey) || planKey.Length > 128)
			throw new ArgumentException("Invalid plan key.", nameof(planKey));
		await using var command = await PostgresCommands.CreateAsync(db, """
			SELECT p.work_count, p.max_work,
			    COUNT(i.work_id) FILTER (WHERE i.status = 'pending' AND j.status = 'queued'
			        AND j.available_at_utc <= clock_timestamp() AND i.expires_at_utc > clock_timestamp()
			        AND p.expires_at_utc > clock_timestamp()),
			    COUNT(i.work_id) FILTER (WHERE i.status = 'pending' AND j.status = 'queued'
			        AND j.available_at_utc > clock_timestamp() AND i.expires_at_utc > clock_timestamp()
			        AND p.expires_at_utc > clock_timestamp()),
			    COUNT(i.work_id) FILTER (WHERE i.status = 'pending' AND j.status = 'running'
			        AND i.expires_at_utc > clock_timestamp() AND p.expires_at_utc > clock_timestamp()),
			    COUNT(i.work_id) FILTER (WHERE i.status = 'completed'
			        AND i.expires_at_utc > clock_timestamp()),
			    COUNT(i.work_id) FILTER (WHERE i.status = 'partial'
			        AND i.expires_at_utc > clock_timestamp()),
			    COUNT(i.work_id) FILTER (WHERE i.status = 'pending' AND j.status = 'failed'
			        AND i.expires_at_utc > clock_timestamp()),
			    COUNT(i.work_id) FILTER (WHERE i.expires_at_utc <= clock_timestamp()
			        OR p.expires_at_utc <= clock_timestamp() OR j.expires_at_utc <= clock_timestamp()),
			    (SELECT COUNT(*) FROM discovery_work_paths replay
			     JOIN discovery_work_items target ON target.work_id = replay.work_id
			     WHERE target.plan_key = p.plan_key AND target.status IN ('completed','partial')
			       AND replay.propagated_at_utc IS NULL AND replay.expires_at_utc > clock_timestamp()
			       AND target.base_continuations_json IS NOT NULL AND target.expires_at_utc > clock_timestamp())
			FROM discovery_work_plans p
			LEFT JOIN discovery_work_items i ON i.plan_key = p.plan_key
			LEFT JOIN jobs j ON j.job_id = i.work_id
			WHERE p.plan_key = @key
			GROUP BY p.plan_key, p.work_count, p.max_work
			""", cancellationToken, ("key", planKey));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		return await reader.ReadAsync(cancellationToken)
			? new DiscoveryPlanStatus(planKey, reader.GetInt32(0), reader.GetInt32(1),
				reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5),
				reader.GetInt64(6), reader.GetInt64(7), reader.GetInt64(8), reader.GetInt64(9)) : null;
	}

	private async Task<DiscoveryEnqueueResult> EnqueueCoreAsync(DiscoveryWorkRequest request, CancellationToken cancellationToken)
	{
		DiscoveryWorkIdentity.Validate(request);
		Guid id = DiscoveryWorkIdentity.WorkId(request);
		if (request.Plan.ExpiresAtUtc <= db.RetentionNowUtc ||
			request.Plan.ExpiresAtUtc > db.RetentionNowUtc.AddDays(45).AddMilliseconds(-10))
			return new(id, DiscoveryEnqueueStatus.PlanExpired);
		await using (var insertPlan = await PostgresCommands.CreateAsync(db, """
			INSERT INTO discovery_work_plans(plan_key,source_id,plan_version,max_work,max_paths,work_count,persisted_at_utc,expires_at_utc)
			VALUES (@key,@source,@version,@max,@paths,0,clock_timestamp(),LEAST(@expiry,clock_timestamp()+INTERVAL '1080 hours'))
			ON CONFLICT (plan_key) DO NOTHING
			""", cancellationToken, ("key", request.Plan.PlanKey), ("source", request.Plan.SourceId),
			("version", request.Plan.PlanVersion), ("max", request.Plan.MaximumWorkItems),
			("paths", request.Plan.MaximumPathsPerWork), ("expiry", request.Plan.ExpiresAtUtc)))
			await insertPlan.ExecuteNonQueryAsync(cancellationToken);
		int count, max, maxPaths;
		DateTime expiry;
		await using (var command = await PostgresCommands.CreateAsync(db, """
			SELECT source_id,plan_version,max_work,max_paths,work_count,expires_at_utc FROM discovery_work_plans
			WHERE plan_key=@key FOR UPDATE
			""", cancellationToken, ("key", request.Plan.PlanKey)))
		await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
		{
			if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("Plan disappeared.");
			if (reader.GetString(0) != request.Plan.SourceId || reader.GetString(1) != request.Plan.PlanVersion ||
				reader.GetInt32(2) != request.Plan.MaximumWorkItems || reader.GetInt32(3) != request.Plan.MaximumPathsPerWork)
				throw new InvalidOperationException("A plan key must never be reused with different policy.");
			max = reader.GetInt32(2); maxPaths = reader.GetInt32(3);
			count = reader.GetInt32(4); expiry = reader.GetDateTime(5);
		}
		if (expiry <= db.RetentionNowUtc || Math.Abs((expiry - request.Plan.ExpiresAtUtc).Ticks) > 10)
			return new(id, DiscoveryEnqueueStatus.PlanExpired);

		string workHash = DiscoveryWorkIdentity.Hash(request.Plan.PlanKey, request.WorkKey);
		string savedRequest = JsonSerializer.Serialize(request);
		bool existing;
		string? savedResults = null;
		string? savedContinuations = null;
		await using (var query = await PostgresCommands.CreateAsync(db, """
			SELECT request_json::text, base_results_json::text, status, route_key,
			    base_continuations_json::text
			FROM discovery_work_items WHERE work_id=@work FOR UPDATE
			""", cancellationToken, ("work", id)))
		await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
		{
			existing = await reader.ReadAsync(cancellationToken);
			if (existing)
			{
				// The identity is independent of paths; compare semantic request fields, not seed/path.
				DiscoveryWorkRequest previous = JsonSerializer.Deserialize<DiscoveryWorkRequest>(reader.GetString(0))!;
				if (previous.Plan != request.Plan || previous.WorkKey != request.WorkKey || previous.RouteKey != request.RouteKey
					|| previous.RequestJson != request.RequestJson)
					throw new InvalidOperationException("Conflicting payload for the same semantic work identity.");
				savedResults = reader.IsDBNull(1) ? null : reader.GetString(1);
				savedContinuations = reader.IsDBNull(4) ? null : reader.GetString(4);
			}
		}
		if (!existing && count >= max) return new(id, DiscoveryEnqueueStatus.PlanFull);
		if (!existing)
		{
			await jobs.EnqueueAsync(new JobRequest(JobType(request.Plan.SourceId), savedRequest, request.Plan.SourceId,
				request.Priority, 5, id), cancellationToken);
			await using (var insert = await PostgresCommands.CreateAsync(db, """
				INSERT INTO discovery_work_items(work_id,plan_key,work_key_hash,source_id,route_key,request_json,
				    persisted_at_utc,expires_at_utc)
				VALUES (@id,@plan,@key,@source,@route,@json::jsonb,clock_timestamp(),@expiry)
				""", cancellationToken, ("id", id), ("plan", request.Plan.PlanKey), ("key", workHash),
				("source", request.Plan.SourceId), ("route", request.RouteKey), ("json", savedRequest), ("expiry", expiry)))
				await insert.ExecuteNonQueryAsync(cancellationToken);
			await using (var increase = await PostgresCommands.CreateAsync(db,
				"UPDATE discovery_work_plans SET work_count=work_count+1 WHERE plan_key=@plan",
				cancellationToken, ("plan", request.Plan.PlanKey)))
				await increase.ExecuteNonQueryAsync(cancellationToken);
		}
		string pathKey = DiscoveryWorkIdentity.PathKey(request);
		int paths;
		await using (var pathCount = await PostgresCommands.CreateAsync(db,
			"SELECT COUNT(*) FROM discovery_work_paths WHERE work_id=@work", cancellationToken, ("work", id)))
			paths = Convert.ToInt32(await pathCount.ExecuteScalarAsync(cancellationToken));
		await using (var known = await PostgresCommands.CreateAsync(db,
			"SELECT 1 FROM discovery_work_paths WHERE work_id=@work AND path_key=@path",
			cancellationToken, ("work", id), ("path", pathKey)))
		{
			if (await known.ExecuteScalarAsync(cancellationToken) is not null)
				return new(id, DiscoveryEnqueueStatus.Duplicate);
		}
		if (paths >= maxPaths) return new(id, DiscoveryEnqueueStatus.PathsFull);
		await using (var insertPath = await PostgresCommands.CreateAsync(db, """
			INSERT INTO discovery_work_paths(work_id,path_key,seed_universe_id,depth,path_json,
			    propagated_at_utc,persisted_at_utc,expires_at_utc)
			VALUES (@work,@path,@seed,@depth,@json::jsonb,
			    CASE WHEN @complete THEN clock_timestamp() ELSE NULL END,clock_timestamp(),@expiry)
			""", cancellationToken, ("work", id), ("path", pathKey), ("seed", request.SeedUniverseId),
			("depth", request.Depth), ("json", request.PathJson),
			("complete", savedResults is not null && savedContinuations is null), ("expiry", expiry)))
			await insertPath.ExecuteNonQueryAsync(cancellationToken);
		if (savedResults is not null)
		{
			List<DiscoveryOrigin> results = JsonSerializer.Deserialize<List<DiscoveryOrigin>>(savedResults) ?? [];
			await MaterializePathsAsync(results, [(pathKey, request.SeedUniverseId, request.Depth, request.PathJson)],
				id, OriginSourceExpiry(request.Plan), cancellationToken);
		}
		return new(id, existing ? DiscoveryEnqueueStatus.PathAdded : DiscoveryEnqueueStatus.Created);
	}

	private async Task<List<(string Key, long? Seed, int Depth, string Path)>> ReadPathsAsync(Guid workId, CancellationToken cancellationToken)
	{
		var paths = new List<(string, long?, int, string)>();
		await using var cmd = await PostgresCommands.CreateAsync(db, """
			SELECT path_key, seed_universe_id, depth, path_json::text FROM discovery_work_paths
			WHERE work_id=@work AND expires_at_utc > clock_timestamp() ORDER BY path_key
			""", cancellationToken, ("work", workId));
		await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
			paths.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt64(1),
				reader.GetInt32(2), reader.GetString(3)));
		return paths;
	}

	private async Task<int> MaterializePathsAsync(IReadOnlyList<DiscoveryOrigin> originals,
		IReadOnlyList<(string Key, long? Seed, int Depth, string Path)> paths, Guid workId,
		DateTime? expiry, CancellationToken cancellationToken)
	{
		var all = new List<DiscoveryOrigin>(originals.Count * paths.Count);
		foreach (var path in paths)
		foreach (DiscoveryOrigin original in originals)
		{
			all.Add(original with
			{
				OriginKey = DiscoveryWorkIdentity.Hash(workId.ToString("D"), path.Key, original.OriginKey),
				WorkId = workId, SeedUniverseId = path.Seed, Depth = path.Depth, PathJson = path.Path
			});
		}
		return await catalog.IngestAsync(all, expiry, cancellationToken);
	}

	// Bootstrap's fixed one-day expiry stops execution only. Its newly discovered evidence
	// follows the catalog's first-persist/fetched 45-day cap; duplicate evidence is never renewed.
	private static DateTime? OriginSourceExpiry(DiscoveryWorkPlan plan) =>
		DiscoveryBootstrapPolicy.IsBootstrapPlan(plan) ? null : plan.ExpiresAtUtc;

	private static string JobType(string sourceId) => sourceId switch
	{
		"roblox_search" => "discovery_search",
		"roblox_recommendations" => "discovery_recommendations",
		"roblox_developer" => "discovery_developer",
		_ => throw new ArgumentException("Unrecognized discovery source.", nameof(sourceId))
	};

	private static void ValidateBudget(DiscoveryRouteBudget budget)
	{
		ArgumentNullException.ThrowIfNull(budget);
		if (string.IsNullOrWhiteSpace(budget.RouteKey) || budget.RouteKey.Length > 128
			|| string.IsNullOrWhiteSpace(budget.ScopeKey) || budget.ScopeKey.Length > 128
			|| budget.RequestsPerWindow is < 1 or > 120
			|| budget.Window < TimeSpan.FromSeconds(10) || budget.Window > TimeSpan.FromHours(1)
			|| budget.MinimumInterval < TimeSpan.FromMilliseconds(250) || budget.MinimumInterval > budget.Window)
			throw new ArgumentException("Invalid explicit network-scope quota policy.", nameof(budget));
	}
}
