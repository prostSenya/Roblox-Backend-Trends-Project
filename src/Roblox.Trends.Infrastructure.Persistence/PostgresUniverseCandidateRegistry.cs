using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Retained, finite campaigns. Reevaluation never renews identity or observation history.</summary>
public sealed class PostgresUniverseCandidateRegistry(TrendsDbContext db, TimeProvider clock) : IUniverseCandidateRegistry
{
	private const long LockKey = 1800242026L;
	private const int MaximumEvaluationsPerPass = 128;

	public async Task RegisterAsync(IReadOnlyList<long> universeIds, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(universeIds);
		if (universeIds.Count > 1000 || universeIds.Any(id => id <= 0))
		{
			throw new ArgumentException("At most 1000 positive Universe IDs are allowed.", nameof(universeIds));
		}
		if (universeIds.Count == 0)
		{
			return;
		}
		long[] ids = universeIds.Distinct().ToArray();
		await using var transaction = db.Database.CurrentTransaction is null
			? await db.Database.BeginTransactionAsync(cancellationToken) : null;
		await using (var delete = await PostgresCommands.CreateAsync(db, """
			DELETE FROM universe_scan_candidates WHERE universe_id = ANY(@ids)
			    AND expires_at_utc <= statement_timestamp()
			""", cancellationToken, ("ids", ids)))
		{
			await delete.ExecuteNonQueryAsync(cancellationToken);
		}
		await using var command = await PostgresCommands.CreateAsync(db, """
			INSERT INTO universe_scan_candidates (universe_id, status, reason, policy_version,
			    first_observed_at_utc, next_evaluation_at_utc, persisted_at_utc, expires_at_utc)
			SELECT id, 'probation', 'initial_observation_period', @version,
			    statement_timestamp(), statement_timestamp(), statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours'
			FROM unnest(@ids) id
			ON CONFLICT (universe_id) DO NOTHING
			""", cancellationToken, ("ids", ids), ("version", UniverseCandidatePolicy.Version));
		await command.ExecuteNonQueryAsync(cancellationToken);
		if (transaction is not null)
		{
			await transaction.CommitAsync(cancellationToken);
		}
	}

	public async Task<UniverseCandidateEvaluationOutcome> RunOnceAsync(CancellationToken cancellationToken)
	{
		DateTime now = clock.GetUtcNow().UtcDateTime;
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		await using (var acquire = await PostgresCommands.CreateAsync(db,
			"SELECT pg_try_advisory_xact_lock(@key)", cancellationToken, ("key", LockKey)))
		{
			if (await acquire.ExecuteScalarAsync(cancellationToken) is not true)
			{
				return new(0, 0, 0, false);
			}
		}
		var due = new List<Candidate>();
		await using (var command = await PostgresCommands.CreateAsync(db, """
			SELECT universe_id, status, first_observed_at_utc
			FROM universe_scan_candidates
			WHERE status IN ('probation','growing') AND next_evaluation_at_utc <= @now
			    AND first_observed_at_utc <= @now AND expires_at_utc > statement_timestamp()
			ORDER BY next_evaluation_at_utc, universe_id LIMIT @limit FOR UPDATE SKIP LOCKED
			""", cancellationToken, ("now", now), ("limit", MaximumEvaluationsPerPass)))
		await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
		{
			while (await reader.ReadAsync(cancellationToken))
			{
				due.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetDateTime(2)));
			}
		}
		var records = new Dictionary<(long Id, string Metric), List<GrowthPoint>>();
		if (due.Count > 0)
		{
			await using var command = await PostgresCommands.CreateAsync(db, """
				SELECT obs.universe_id, obs.metric_key, obs.observed_at_utc, obs.value
				FROM game_observations obs
				JOIN universe_scan_candidates campaign ON campaign.universe_id = obs.universe_id
				WHERE obs.universe_id = ANY(@ids) AND obs.source_id = 'roblox' AND obs.entity_kind = 'game'
				    AND ((obs.metric_key = 'ccu' AND obs.unit_scale = 'concurrent_players')
				        OR (obs.metric_key = 'visits' AND obs.unit_scale = 'count'))
				    AND obs.data_quality = 'observed' AND obs.region IS NULL AND obs.language IS NULL
				    AND obs.window_start_utc = obs.observed_at_utc AND obs.window_end_utc = obs.observed_at_utc
				    AND obs.value >= 0 AND obs.value = TRUNC(obs.value)
				    AND obs.observed_at_utc BETWEEN
				        LEAST(@now, campaign.first_observed_at_utc + INTERVAL '720 hours') - INTERVAL '174 hours'
				        AND LEAST(@now, campaign.first_observed_at_utc + INTERVAL '720 hours')
				    AND obs.expires_at_utc > statement_timestamp()
				ORDER BY obs.universe_id, obs.metric_key, obs.observed_at_utc
				""", cancellationToken, ("ids", due.Select(candidate => candidate.Id).ToArray()),
				("now", now));
			await using var reader = await command.ExecuteReaderAsync(cancellationToken);
			while (await reader.ReadAsync(cancellationToken))
			{
				var key = (reader.GetInt64(0), reader.GetString(1));
				if (records.TryGetValue(key, out var values) == false)
				{
					records[key] = values = [];
				}
				values.Add(new(reader.GetDateTime(2), reader.GetDecimal(3)));
			}
		}
		int promoted = 0;
		int excluded = 0;
		foreach (Candidate candidate in due)
		{
			IReadOnlyList<GrowthPoint> ccu = records.GetValueOrDefault((candidate.Id, "ccu")) ?? [];
			IReadOnlyList<GrowthPoint> visits = records.GetValueOrDefault((candidate.Id, "visits")) ?? [];
			UniverseCandidateDecision decision = UniverseCandidatePolicy.Decide(candidate.Status, candidate.FirstObservedAtUtc, ccu, visits, now);
			await using var save = await PostgresCommands.CreateAsync(db, """
				UPDATE universe_scan_candidates SET status = @status, reason = @reason, policy_version = @version,
				    next_evaluation_at_utc = @next,
				    decided_at_utc = CASE WHEN @status IN ('promoted','excluded') THEN @now ELSE decided_at_utc END
				WHERE universe_id = @id AND expires_at_utc > statement_timestamp()
				""", cancellationToken, ("id", candidate.Id), ("status", decision.Status), ("reason", decision.Reason),
				("version", UniverseCandidatePolicy.Version), ("now", now), ("next", now + UniverseCandidatePolicy.EvaluationInterval));
			await save.ExecuteNonQueryAsync(cancellationToken);
			if (decision.Status == "promoted")
			{
				promoted++;
			}
			if (decision.Status == "excluded")
			{
				excluded++;
			}
		}
		await transaction.CommitAsync(cancellationToken);
		return new(due.Count, promoted, excluded, true);
	}

	private sealed record Candidate(long Id, string Status, DateTime FirstObservedAtUtc);
}
