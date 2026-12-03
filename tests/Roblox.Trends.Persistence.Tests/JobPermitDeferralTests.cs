using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class JobPermitDeferralTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task RepeatedLocalDenialsPreserveRetryBudgetAndExpiry()
	{
		await using var db = fixture.CreateContext();
		IJobQueue queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collection", "{}", "roblox", MaxAttempts: 3), default);
		var expiry = await db.Jobs.Where(row => row.JobId == id).Select(row => row.ExpiresAtUtc).SingleAsync();
		for (var index = 0; index < 5; index++)
		{
			var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
			Assert.Equal(1, lease.AttemptCount);
			var retryAt = DateTime.UtcNow.AddSeconds(10);
			Assert.True(await queue.DeferAsync(id, lease.LeaseToken, "shared_rate_limited", retryAt, default));
			Assert.False(await queue.DeferAsync(id, lease.LeaseToken, "shared_rate_limited", retryAt, default));
			var row = await db.Jobs.AsNoTracking().SingleAsync(row => row.JobId == id);
			Assert.Equal("queued", row.Status);
			Assert.Equal(0, row.AttemptCount);
			Assert.Null(row.LeaseToken);
			Assert.Null(row.LeaseOwner);
			Assert.Null(row.LeaseUntilUtc);
			Assert.Null(row.FinishedAtUtc);
			Assert.Equal(expiry, row.ExpiresAtUtc);
			Assert.True(row.AvailableAtUtc >= retryAt.AddTicks(-10));
			Assert.Null(await queue.ClaimAsync(["collection"], "roblox", "early", TimeSpan.FromMinutes(1), default));
			await MakeDueAsync(db, id);
		}
		var finalLease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		Assert.True(await queue.CompleteAsync(id, finalLease.LeaseToken, null, default));
	}

	[Fact]
	public async Task DeferralRefundsOnlyCurrentClaimAndRealFailuresRemainBounded()
	{
		await using var db = fixture.CreateContext();
		IJobQueue queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collection", "{}", "roblox", MaxAttempts: 3), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		Assert.True(await queue.FailOrRetryAsync(id, lease.LeaseToken, "http_error", true, TimeSpan.Zero, default));
		lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		Assert.Equal(2, lease.AttemptCount);
		Assert.True(await queue.DeferAsync(id, lease.LeaseToken, "shared_rate_limited", DateTime.UtcNow.AddSeconds(5), default));
		Assert.Equal(1, await db.Jobs.Where(row => row.JobId == id).Select(row => row.AttemptCount).SingleAsync());
		await MakeDueAsync(db, id);
		for (var attempt = 2; attempt <= 3; attempt++)
		{
			lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
			Assert.Equal(attempt, lease.AttemptCount);
			Assert.True(await queue.FailOrRetryAsync(id, lease.LeaseToken, "http_error", true, TimeSpan.Zero, default));
		}
		Assert.Equal("failed", await db.Jobs.Where(row => row.JobId == id).Select(row => row.Status).SingleAsync());
		Assert.Null(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
	}

	[Fact]
	public async Task StaleLeaseAndConcurrentDeferralsCannotRefundAnotherAttempt()
	{
		await using var db = fixture.CreateContext();
		IJobQueue queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collection", "{}", "roblox"), default);
		var old = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "first", TimeSpan.FromMinutes(1), default));
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET lease_until_utc=clock_timestamp()-INTERVAL '1 second' WHERE job_id={id}");
		Assert.False(await queue.DeferAsync(id, old.LeaseToken, "shared_rate_limited", DateTime.UtcNow.AddSeconds(5), default));
		var current = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "second", TimeSpan.FromMinutes(1), default));
		Assert.False(await queue.DeferAsync(id, old.LeaseToken, "shared_rate_limited", DateTime.UtcNow.AddSeconds(5), default));
		var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
		{
			await using var concurrentDb = fixture.CreateContext();
			return await ((IJobQueue)new PostgresJobQueue(concurrentDb)).DeferAsync(id, current.LeaseToken,
				"shared_rate_limited", DateTime.UtcNow.AddSeconds(5), default);
		}));
		Assert.Single(outcomes, changed => changed);
		Assert.Equal(1, await db.Jobs.Where(row => row.JobId == id).Select(row => row.AttemptCount).SingleAsync());
	}

	[Theory]
	[InlineData("lease_until_utc")]
	[InlineData("expires_at_utc")]
	public async Task ExpiryWhileWaitingForRowLockCannotRefundAttempt(string expiryColumn)
	{
		await using var db = fixture.CreateContext();
		IJobQueue queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collection", "{}", "roblox"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
		await using var blocker = new NpgsqlConnection(fixture.ConnectionString);
		await blocker.OpenAsync(timeout.Token);
		await using var transaction = await blocker.BeginTransactionAsync(timeout.Token);
		await using (var command = new NpgsqlCommand($"UPDATE jobs SET {expiryColumn}=clock_timestamp()+INTERVAL '2 seconds' WHERE job_id=@id", blocker, transaction))
		{
			command.Parameters.AddWithValue("id", id);
			await command.ExecuteNonQueryAsync(timeout.Token);
		}
		await using var waitingDb = fixture.CreateContext();
		await waitingDb.Database.OpenConnectionAsync(timeout.Token);
		var pid = ((NpgsqlConnection)waitingDb.Database.GetDbConnection()).ProcessID;
		var pending = ((IJobQueue)new PostgresJobQueue(waitingDb)).DeferAsync(id, lease.LeaseToken,
			"shared_rate_limited", DateTime.UtcNow.AddSeconds(10), timeout.Token);
		await using var observe = new NpgsqlConnection(fixture.ConnectionString);
		await observe.OpenAsync(timeout.Token);
		await using var blocked = new NpgsqlCommand("SELECT wait_event_type='Lock' FROM pg_stat_activity WHERE pid=@pid", observe);
		blocked.Parameters.AddWithValue("pid", pid);
		while (await blocked.ExecuteScalarAsync(timeout.Token) is not true)
		{
			Assert.False(pending.IsCompleted);
			await Task.Delay(10, timeout.Token);
		}
		await using (var expire = new NpgsqlCommand($"SELECT pg_sleep(GREATEST(0,EXTRACT(EPOCH FROM ({expiryColumn}-clock_timestamp())))+0.05) FROM jobs WHERE job_id=@id", blocker, transaction))
		{
			expire.Parameters.AddWithValue("id", id);
			await expire.ExecuteNonQueryAsync(timeout.Token);
		}
		await transaction.CommitAsync(timeout.Token);
		Assert.False(await pending);
		Assert.Equal(1, await db.Jobs.IgnoreQueryFilters().Where(row => row.JobId == id).Select(row => row.AttemptCount).SingleAsync());
	}

	[Fact]
	public async Task DeferralBoundsDeadlineAndNeverExtendsRetention()
	{
		await using var db = fixture.CreateContext();
		IJobQueue queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collection", "{}", "roblox"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		await Assert.ThrowsAsync<ArgumentException>(() => queue.DeferAsync(id, lease.LeaseToken,
			"shared_budget_unavailable", DateTime.UtcNow.AddSeconds(5), default));
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => queue.DeferAsync(id, lease.LeaseToken,
			"shared_rate_limited", DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified), default));
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => queue.DeferAsync(id, lease.LeaseToken,
			"shared_rate_limited", DateTime.UtcNow.AddDays(2), default));
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET expires_at_utc=clock_timestamp()+INTERVAL '10 seconds' WHERE job_id={id}");
		var expiry = await db.Jobs.Where(row => row.JobId == id).Select(row => row.ExpiresAtUtc).SingleAsync();
		Assert.True(await queue.DeferAsync(id, lease.LeaseToken, "shared_rate_limited", DateTime.UtcNow.AddMinutes(1), default));
		var row = await db.Jobs.AsNoTracking().SingleAsync(row => row.JobId == id);
		Assert.Equal(expiry, row.ExpiresAtUtc);
		Assert.Equal(expiry, row.AvailableAtUtc);
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET persisted_at_utc=clock_timestamp()-INTERVAL '1 day', expires_at_utc=clock_timestamp()-INTERVAL '1 second' WHERE job_id={id}");
		Assert.Null(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		Assert.False(await queue.DeferAsync(id, lease.LeaseToken, "shared_rate_limited", DateTime.UtcNow.AddMinutes(1), default));
	}

	[Fact]
	public async Task PastPermitTimeStillDefersWithoutBusyLoop()
	{
		await using var db = fixture.CreateContext();
		IJobQueue queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collection", "{}", "roblox"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		var before = DateTime.UtcNow;
		Assert.True(await queue.DeferAsync(id, lease.LeaseToken, "shared_rate_limited", before.AddMinutes(-1), default));
		var available = await db.Jobs.Where(row => row.JobId == id).Select(row => row.AvailableAtUtc).SingleAsync();
		Assert.True(available >= before.AddSeconds(1));
		Assert.Null(await queue.ClaimAsync(["collection"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
	}

	private static Task MakeDueAsync(TrendsDbContext db, Guid id) =>
		db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET available_at_utc=clock_timestamp()-INTERVAL '1 second' WHERE job_id={id}");
}
