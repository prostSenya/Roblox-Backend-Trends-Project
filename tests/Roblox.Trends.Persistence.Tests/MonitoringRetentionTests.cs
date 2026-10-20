using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class MonitoringRetentionTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly string[] s_tables =
	[
		"monitoring_worker_heartbeats", "monitoring_supervisor_children", "monitoring_observation_deadlines",
		"monitoring_alert_incidents", "monitoring_alert_transitions", "monitoring_alert_evaluations", "monitoring_events"
	];

	public async Task InitializeAsync()
	{
		await fixture.ResetAsync();
		await using var db = fixture.CreateContext();
		await db.Database.ExecuteSqlRawAsync("""
			TRUNCATE monitoring_worker_heartbeats, monitoring_supervisor_children,
			    monitoring_observation_deadlines, monitoring_alert_transitions,
			    monitoring_alert_incidents, monitoring_alert_evaluations, monitoring_events
			""");
	}

	public Task DisposeAsync() => Task.CompletedTask;

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task WorkerPulseAndGracefulStopPreserveFirstExpiry(bool stop)
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresWorkerHeartbeatStore(db);
		WorkerHeartbeatPulse pulse = WorkerPulse();
		await store.PulseAsync(pulse, default);
		WorkerState first = await ReadWorkerAsync(pulse.InstanceId);

		if (stop)
		{
			await store.StopAsync(pulse.InstanceId, default);
		}
		else
		{
			await store.PulseAsync(pulse with { LastErrorCode = "source_network_error" }, default);
		}

		WorkerState updated = await ReadWorkerAsync(pulse.InstanceId);
		Assert.Equal(first.ExpiresAtUtc, updated.ExpiresAtUtc);
		Assert.Equal(first.StartedAtUtc, updated.StartedAtUtc);
		if (stop)
		{
			Assert.NotNull(updated.StoppedAtUtc);
		}
		else
		{
			Assert.Equal("source_network_error", updated.LastErrorCode);
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SupervisorPulseAndOwnerStopPreserveFirstExpiry(bool stop)
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresSupervisorChildStore(db);
		SupervisorChildPulse pulse = ChildPulse();
		await store.PulseAsync(pulse, default);
		ChildState first = await ReadChildAsync(pulse.ChildId);

		if (stop)
		{
			await store.StopOwnerAsync(pulse.OwnerId, default);
		}
		else
		{
			await store.PulseAsync(pulse with { ProcessExited = true }, default);
		}

		ChildState updated = await ReadChildAsync(pulse.ChildId);
		Assert.Equal(first.ExpiresAtUtc, updated.ExpiresAtUtc);
		Assert.Equal(first.StartedAtUtc, updated.StartedAtUtc);
		if (stop)
		{
			Assert.NotNull(updated.OwnerStoppedAtUtc);
		}
		else
		{
			Assert.NotNull(updated.ExitedAtUtc);
		}
	}

	[Fact]
	public async Task GracefullyStoppedWorkerCannotBeRevivedByAnotherPulse()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresWorkerHeartbeatStore(db);
		WorkerHeartbeatPulse pulse = WorkerPulse();
		await store.PulseAsync(pulse, default);
		await store.StopAsync(pulse.InstanceId, default);
		WorkerState stopped = await ReadWorkerAsync(pulse.InstanceId);

		await store.PulseAsync(pulse with { LastErrorCode = "unexpected_late_pulse" }, default);

		Assert.Equal(stopped, await ReadWorkerAsync(pulse.InstanceId));
		MonitoringRuntimeComponent component = Assert.Single((await RuntimeAsync(db)).Components,
			item => item.InstanceId == pulse.InstanceId);
		Assert.Equal("stopped", component.ProcessState);
	}

	[Fact]
	public async Task StoppedSupervisorOwnerCannotReviveItsChildAttestation()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresSupervisorChildStore(db);
		SupervisorChildPulse pulse = ChildPulse();
		await store.PulseAsync(pulse, default);
		await store.StopOwnerAsync(pulse.OwnerId, default);
		ChildState stopped = await ReadChildAsync(pulse.ChildId);

		await Assert.ThrowsAsync<InvalidOperationException>(() => store.PulseAsync(pulse, default));

		Assert.Equal(stopped, await ReadChildAsync(pulse.ChildId));
		Assert.DoesNotContain((await RuntimeAsync(db)).Components, item => item.InstanceId == pulse.ChildId);
	}

	[Fact]
	public async Task ExpiredWorkerPulseCannotRenewOldRowAndCanInsertAfterCleanup()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresWorkerHeartbeatStore(db);
		WorkerHeartbeatPulse pulse = WorkerPulse();
		await store.PulseAsync(pulse, default);
		await AgeTableAsync("monitoring_worker_heartbeats");
		WorkerState expired = await ReadWorkerAsync(pulse.InstanceId);
		Assert.True(expired.ExpiresAtUtc < DateTime.UtcNow);
		Assert.DoesNotContain((await RuntimeAsync(db)).Components, item => item.InstanceId == pulse.InstanceId);

		await store.PulseAsync(pulse, default);

		Assert.Equal(expired, await ReadWorkerAsync(pulse.InstanceId));
		Assert.DoesNotContain((await RuntimeAsync(db)).Components, item => item.InstanceId == pulse.InstanceId);
		Assert.Equal(1, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(10, default))["monitoring_worker_heartbeats"]);
		DateTime beforeInsert = await DatabaseNowAsync(db);
		// A fresh retained row may describe the same process incarnation after old evidence was deleted.
		await store.PulseAsync(pulse, default);
		DateTime afterInsert = await DatabaseNowAsync(db);
		WorkerState reinserted = await ReadWorkerAsync(pulse.InstanceId);
		Assert.InRange(reinserted.ExpiresAtUtc, beforeInsert.AddDays(45), afterInsert.AddDays(45));
		Assert.Contains((await RuntimeAsync(db)).Components, item => item.InstanceId == pulse.InstanceId);
	}

	[Fact]
	public async Task ExpiredSupervisorPulseCannotRenewOldRowAndCanInsertAfterCleanup()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresSupervisorChildStore(db);
		SupervisorChildPulse pulse = ChildPulse();
		await store.PulseAsync(pulse, default);
		await AgeTableAsync("monitoring_supervisor_children");
		ChildState expired = await ReadChildAsync(pulse.ChildId);
		Assert.True(expired.ExpiresAtUtc < DateTime.UtcNow);

		// The owning process must stay alive while cleanup removes its expired retained segment.
		await store.PulseAsync(pulse, default);

		Assert.Equal(expired, await ReadChildAsync(pulse.ChildId));
		Assert.DoesNotContain((await RuntimeAsync(db)).Components, item => item.InstanceId == pulse.ChildId);
		Assert.Equal(1, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(10, default))["monitoring_supervisor_children"]);
		DateTime beforeInsert = await DatabaseNowAsync(db);
		await store.PulseAsync(pulse, default);
		DateTime afterInsert = await DatabaseNowAsync(db);
		ChildState reinserted = await ReadChildAsync(pulse.ChildId);
		Assert.InRange(reinserted.ExpiresAtUtc, beforeInsert.AddDays(45), afterInsert.AddDays(45));
		Assert.Contains((await RuntimeAsync(db)).Components, item => item.InstanceId == pulse.ChildId);
	}

	[Theory]
	[InlineData("owner")]
	[InlineData("role")]
	[InlineData("source")]
	[InlineData("pid")]
	public async Task ExpiredSupervisorEvidenceStillRejectsDifferentIdentity(string dimension)
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresSupervisorChildStore(db);
		SupervisorChildPulse pulse = ChildPulse();
		await store.PulseAsync(pulse, default);
		await AgeTableAsync("monitoring_supervisor_children");
		ChildState expired = await ReadChildAsync(pulse.ChildId);
		SupervisorChildPulse mismatch = dimension switch
		{
			"owner" => pulse with { OwnerId = Guid.NewGuid() },
			"role" => pulse with { Role = "analysis" },
			"source" => pulse with { SourceId = "roblox" },
			"pid" => pulse with { ProcessId = pulse.ProcessId + 1 },
			_ => throw new ArgumentOutOfRangeException(nameof(dimension))
		};

		await Assert.ThrowsAsync<InvalidOperationException>(() => store.PulseAsync(mismatch, default));

		Assert.Equal(expired, await ReadChildAsync(pulse.ChildId));
	}

	[Fact]
	public async Task ExpiredStoppedSupervisorEvidenceStillRejectsItsPreviousOwner()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresSupervisorChildStore(db);
		SupervisorChildPulse pulse = ChildPulse();
		await store.PulseAsync(pulse, default);
		await store.StopOwnerAsync(pulse.OwnerId, default);
		await AgeTableAsync("monitoring_supervisor_children");
		ChildState expired = await ReadChildAsync(pulse.ChildId);

		await Assert.ThrowsAsync<InvalidOperationException>(() => store.PulseAsync(pulse, default));

		Assert.Equal(expired, await ReadChildAsync(pulse.ChildId));
	}

	[Fact]
	public async Task PulseWaitingForStopTransactionRechecksStoppedOwnerAfterExpiry()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		SupervisorChildPulse pulse = ChildPulse();
		DateTime expiryUtc;
		await using (var seed = fixture.CreateContext())
		{
			await new PostgresSupervisorChildStore(seed).PulseAsync(pulse, timeout.Token);
			await seed.Database.ExecuteSqlInterpolatedAsync($"""
				UPDATE monitoring_supervisor_children
				SET expires_at_utc=clock_timestamp()+INTERVAL '5 seconds'
				WHERE child_instance_id={pulse.ChildId}
				""", timeout.Token);
			expiryUtc = (await ReadChildAsync(pulse.ChildId)).ExpiresAtUtc;
		}

		await using var stopped = fixture.CreateContext();
		await using var stopTransaction = await stopped.Database.BeginTransactionAsync(timeout.Token);
		await new PostgresSupervisorChildStore(stopped).StopOwnerAsync(pulse.OwnerId, timeout.Token);
		DateTime? stoppedAtUtc = await stopped.Database.SqlQuery<DateTime?>($"""
			SELECT owner_stopped_at_utc AS "Value"
			FROM monitoring_supervisor_children WHERE child_instance_id={pulse.ChildId}
			""").SingleAsync(timeout.Token);
		Assert.NotNull(stoppedAtUtc);

		await using var waiting = fixture.CreateContext();
		await waiting.Database.OpenConnectionAsync(timeout.Token);
		int processId = ((NpgsqlConnection)waiting.Database.GetDbConnection()).ProcessID;
		Task pendingPulse = new PostgresSupervisorChildStore(waiting).PulseAsync(pulse, timeout.Token);
		await using var observer = new NpgsqlConnection(fixture.ConnectionString);
		await observer.OpenAsync(timeout.Token);
		bool committed = false;
		try
		{
			while (true)
			{
				await using var probe = new NpgsqlCommand("""
					SELECT EXISTS(SELECT 1 FROM pg_stat_activity
					WHERE pid=@pid AND wait_event_type='Lock')
					""", observer);
				probe.Parameters.AddWithValue("pid", processId);
				if (await probe.ExecuteScalarAsync(timeout.Token) is true)
				{
					break;
				}
				Assert.False(pendingPulse.IsCompleted, "The competing pulse must reach the held row lock.");
				await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
			}

			// Observe the real database boundary while retaining the stop's row lock.
			// A fixed delay would not prove that the waiting statement spans expiry.
			while (true)
			{
				await using var probe = new NpgsqlCommand("SELECT clock_timestamp() >= @expiry", observer);
				probe.Parameters.AddWithValue("expiry", expiryUtc);
				if (await probe.ExecuteScalarAsync(timeout.Token) is true)
				{
					break;
				}
				await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
			}
			Assert.False(pendingPulse.IsCompleted);
			await stopTransaction.CommitAsync(timeout.Token);
			committed = true;
		}
		finally
		{
			if (committed == false)
			{
				await stopTransaction.RollbackAsync(CancellationToken.None);
			}
		}

		await Assert.ThrowsAsync<InvalidOperationException>(() => pendingPulse);
		ChildState actual = await ReadChildAsync(pulse.ChildId);
		Assert.Equal(stoppedAtUtc, actual.OwnerStoppedAtUtc);
		Assert.Equal(expiryUtc, actual.ExpiresAtUtc);
	}

	[Fact]
	public async Task NewMonitoringTablesHideExpiredEvidenceAndCleanupIsBoundedAndIdempotent()
	{
		await using var db = fixture.CreateContext();
		WorkerHeartbeatPulse oldWorker = WorkerPulse();
		SupervisorChildPulse oldChild = ChildPulse();
		await new PostgresWorkerHeartbeatStore(db).PulseAsync(oldWorker, default);
		await new PostgresSupervisorChildStore(db).PulseAsync(oldChild, default);
		var queue = new PostgresJobQueue(db);
		Guid jobId = await queue.EnqueueAsync(new JobRequest("collection", "{\"universeId\":91}", "roblox"), default);
		IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Monitoring:ObservationDeadlines:Enabled"] = "true"
		}).Build();
		await new PostgresObservationDeadlineStore(db, configuration).RecordScheduledAsync(jobId, 91, "charts", default);
		JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "monitoring-retention-test",
			TimeSpan.FromMinutes(2), default));
		Assert.True(await queue.FailOrRetryAsync(jobId, lease.LeaseToken, "source_access_denied", false, TimeSpan.Zero, default));
		MonitoringAlertEvaluation evaluation = await new PostgresMonitoringAlertStore(db, TimeProvider.System).EvaluateOnceAsync(default);
		Assert.Equal(1, evaluation.Opened);
		var alerts = new PostgresMonitoringAlertReader(db, TimeProvider.System);
		Guid incidentId = Assert.Single((await alerts.ReadAsync(new MonitoringAlertsQuery(), default)).Items).IncidentId;
		Assert.NotNull(await alerts.ReadDetailAsync(incidentId, default));
		var events = new PostgresMonitoringEventReader(db, TimeProvider.System);
		var eventQuery = new MonitoringEventsQuery(null, null, null, jobId, null);
		Assert.NotEmpty((await events.ReadAsync(eventQuery, default)).Items);
		// Keep a live scheduling decision so expiry of its linked obligation is visible in the read model.
		await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO candidate_monitor_snapshots
			    (id,universe_id,mode,reason,qualification_status,qualification_policy_version,
			     mode_since_utc,persisted_at_utc,next_due_at_utc,expires_at_utc)
			VALUES ({Guid.NewGuid()},91,'active','retention_fixture','unknown','retention-fixture-v1',
			    statement_timestamp(),statement_timestamp(),statement_timestamp()+INTERVAL '6 hours',
			    statement_timestamp()+INTERVAL '45 days')
			""");
		var diagnostics = new PostgresMonitoringDiagnosticsReader(db, TimeProvider.System, MonitoringExpectedWorkersPolicy.Empty);
		Assert.Equal(jobId, Assert.Single((await diagnostics.ReadObservationFreshnessAsync(new MonitoringFreshnessQuery(), default)).Items)
			.LastScheduledJobId);

		var expectedExpired = new Dictionary<string, long>();
		foreach (string table in s_tables)
		{
			expectedExpired[table] = await CountAsync(table);
			Assert.True(expectedExpired[table] > 0, $"The fixture must create real evidence in {table}.");
			await AgeTableAsync(table);
		}
		WorkerHeartbeatPulse liveWorker = WorkerPulse();
		SupervisorChildPulse liveChild = ChildPulse();
		await new PostgresWorkerHeartbeatStore(db).PulseAsync(liveWorker, default);
		await new PostgresSupervisorChildStore(db).PulseAsync(liveChild, default);

		MonitoringRuntimeReport runtime = await diagnostics.ReadRuntimeAsync(default);
		Assert.DoesNotContain(runtime.Components, item => item.InstanceId == oldWorker.InstanceId || item.InstanceId == oldChild.ChildId);
		Assert.Contains(runtime.Components, item => item.InstanceId == liveWorker.InstanceId);
		Assert.Contains(runtime.Components, item => item.InstanceId == liveChild.ChildId);
		MonitoringAlertsPage expiredAlerts = await alerts.ReadAsync(new MonitoringAlertsQuery(), default);
		Assert.Empty(expiredAlerts.Items);
		Assert.Null(expiredAlerts.LastEvaluationAtUtc);
		Assert.Null(await alerts.ReadDetailAsync(incidentId, default));
		Assert.Empty((await events.ReadAsync(eventQuery, default)).Items);
		Assert.Null(Assert.Single((await diagnostics.ReadObservationFreshnessAsync(new MonitoringFreshnessQuery(), default)).Items)
			.LastScheduledJobId);

		var cleanup = new PostgresRetentionCleanup(db);
		var deleted = s_tables.ToDictionary(table => table, _ => 0L);
		for (int pass = 0; pass < 10; pass++)
		{
			IReadOnlyDictionary<string, int> result = await cleanup.DeleteExpiredAsync(2, default);
			Assert.All(result.Values, count => Assert.InRange(count, 0, 2));
			foreach (string table in s_tables)
			{
				deleted[table] += result[table];
			}
			if (result.Values.All(count => count == 0))
			{
				break;
			}
		}
		foreach (string table in s_tables)
		{
			Assert.Equal(expectedExpired[table], deleted[table]);
			long expectedRemaining = table is "monitoring_worker_heartbeats" or "monitoring_supervisor_children" ? 1 : 0;
			Assert.Equal(expectedRemaining, await CountAsync(table));
		}
		Assert.All((await cleanup.DeleteExpiredAsync(2, default)).Values, count => Assert.Equal(0, count));
	}

	private static WorkerHeartbeatPulse WorkerPulse() => new(Guid.NewGuid(), "collection", "roblox",
		DateTime.UtcNow.AddMinutes(-5), null, null, null);

	private static SupervisorChildPulse ChildPulse() => new(Guid.NewGuid(), Guid.NewGuid(), "collection", "youtube", 12345, false);

	private static Task<DateTime> DatabaseNowAsync(TrendsDbContext db) =>
		db.Database.SqlQueryRaw<DateTime>("SELECT statement_timestamp() AS \"Value\"").SingleAsync();

	private static Task<MonitoringRuntimeReport> RuntimeAsync(TrendsDbContext db) =>
		new PostgresMonitoringDiagnosticsReader(db, TimeProvider.System, MonitoringExpectedWorkersPolicy.Empty).ReadRuntimeAsync(default);

	private async Task<WorkerState> ReadWorkerAsync(Guid instanceId)
	{
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var command = new NpgsqlCommand("""
			SELECT started_at_utc,last_heartbeat_utc,expires_at_utc,stopped_at_utc,last_error_code
			FROM monitoring_worker_heartbeats WHERE instance_id=@id
			""", connection);
		command.Parameters.AddWithValue("id", instanceId);
		await using var reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());
		return new WorkerState(reader.GetDateTime(0), reader.GetDateTime(1), reader.GetDateTime(2),
			reader.IsDBNull(3) ? null : reader.GetDateTime(3), reader.IsDBNull(4) ? null : reader.GetString(4));
	}

	private async Task<ChildState> ReadChildAsync(Guid childId)
	{
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var command = new NpgsqlCommand("""
			SELECT started_at_utc,last_owner_heartbeat_utc,expires_at_utc,exited_at_utc,owner_stopped_at_utc
			FROM monitoring_supervisor_children WHERE child_instance_id=@id
			""", connection);
		command.Parameters.AddWithValue("id", childId);
		await using var reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());
		return new ChildState(reader.GetDateTime(0), reader.GetDateTime(1), reader.GetDateTime(2),
			reader.IsDBNull(3) ? null : reader.GetDateTime(3), reader.IsDBNull(4) ? null : reader.GetDateTime(4));
	}

	private async Task<long> CountAsync(string table)
	{
		Assert.Contains(table, s_tables);
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
		return (long)(await command.ExecuteScalarAsync())!;
	}

	private async Task AgeTableAsync(string table)
	{
		Assert.Contains(table, s_tables);
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		var timestamps = new List<string>();
		await using (var columns = new NpgsqlCommand("""
			SELECT column_name FROM information_schema.columns
			WHERE table_schema='public' AND table_name=@table AND data_type='timestamp with time zone'
			ORDER BY ordinal_position
			""", connection))
		{
			columns.Parameters.AddWithValue("table", table);
			await using var reader = await columns.ExecuteReaderAsync();
			while (await reader.ReadAsync())
			{
				timestamps.Add(reader.GetString(0));
			}
		}
		Assert.Contains("expires_at_utc", timestamps);
		Assert.All(timestamps, name => Assert.True(name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_')));
		// Shift the entire lifetime together, including future immutable persisted_at fields,
		// so CHECK constraints remain enabled and all comparisons use the real database clock.
		string assignments = string.Join(", ", timestamps.Select(column => $"{column}={column}-INTERVAL '46 days'"));
		await using var age = new NpgsqlCommand($"UPDATE {table} SET {assignments}", connection);
		await age.ExecuteNonQueryAsync();
	}

	private sealed record WorkerState(DateTime StartedAtUtc, DateTime LastHeartbeatUtc, DateTime ExpiresAtUtc,
		DateTime? StoppedAtUtc, string? LastErrorCode);

	private sealed record ChildState(DateTime StartedAtUtc, DateTime LastOwnerHeartbeatUtc, DateTime ExpiresAtUtc,
		DateTime? ExitedAtUtc, DateTime? OwnerStoppedAtUtc);
}
