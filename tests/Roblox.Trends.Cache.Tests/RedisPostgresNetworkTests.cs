using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Cache;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Roblox.Trends.Persistence.Tests;
using StackExchange.Redis;
using Xunit;
using Xunit.Abstractions;

namespace Roblox.Trends.Cache.Tests;

public sealed class RedisPostgresNetworkTests(ITestOutputHelper output)
{
	[RedisNetworkFact]
	public async Task ActualTcpCachePreservesPostgresAuthorityAndBoundsConcurrentFallback()
	{
		string repository = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
		await ValidateOwnedPostgresAsync(repository);
		var postgres = new PostgresFixture();
		await postgres.InitializeAsync();
		try
		{
			Guid snapshotId = Guid.NewGuid();
			Guid shortId = Guid.NewGuid();
			await using var redis = new RedisNetworkProcess(repository, [snapshotId, shortId]);
			await redis.StartAsync();
			output.WriteLine($"Owned Redis loopback port={redis.Port}; evidence={redis.RunDirectory}; PostgreSQL uses only random disposable fixture database.");
			var probe = new RedisNetworkSqlProbe();
			await using ServiceProvider services = Services(postgres.ConnectionString, redis.ConnectionString, probe, TimeProvider.System);
			IConnectionMultiplexer connection = services.GetRequiredService<IConnectionMultiplexer>();
			IDatabase database = connection.GetDatabase();
			await WaitConnectedAsync(database);
			string firstRunId = await redis.ReadRunIdAsync();
			await redis.AssertAclDeniesAsync("SET", RedisNetworkProcess.Key(Guid.NewGuid()), "foreign");
			await redis.AssertAclDeniesAsync("FLUSHALL");
			await redis.AssertAclDeniesAsync("CONFIG", "SET", "maxmemory", "0");
			output.WriteLine("Actual ACL rejects foreign key SET, FLUSHALL and CONFIG SET.");
			IRedisSnapshotCache wire = services.GetRequiredService<IRedisSnapshotCache>();
			byte[] wireProbe = Encoding.UTF8.GetBytes("synthetic-wire-probe");
			await wire.SetAsync(RedisNetworkProcess.Key(snapshotId), wireProbe, TimeSpan.FromSeconds(30), default);
			Assert.Equal(wireProbe, await wire.GetAsync(RedisNetworkProcess.Key(snapshotId), default));
			await wire.SetAsync(RedisNetworkProcess.Key(snapshotId), wireProbe, TimeSpan.FromMilliseconds(1250), default);
			Assert.Equal(wireProbe, await wire.GetAsync(RedisNetworkProcess.Key(snapshotId), default));
			await redis.AssertExpiryWriteCommandsAsync();
			await wire.DeleteAsync(RedisNetworkProcess.Key(snapshotId), default);
			output.WriteLine("Production RedisSnapshotCache TTL/GET/DEL round-trip passed; actual server commandstats confirms SETEX and PSETEX.");

			AnalysisSnapshotDto snapshot = Snapshot(snapshotId);
			await SeedAsync(postgres, snapshot, UtcNow().AddDays(1));
			await AssertReadAsync(services, snapshot);
			Assert.Equal(1, probe.PayloadReads);
			byte[] initialEnvelope = Assert.IsType<byte[]>(await wire.GetAsync(RedisNetworkProcess.Key(snapshotId), default));
			using (JsonDocument envelope = JsonDocument.Parse(initialEnvelope))
			{
				Assert.Equal(DateTimeKind.Utc, envelope.RootElement.GetProperty("expiresAtUtc").GetDateTime().Kind);
				AnalysisSnapshotDto decoded = Assert.IsType<AnalysisSnapshotDto>(envelope.RootElement.GetProperty("snapshot")
					.Deserialize<AnalysisSnapshotDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
				Assert.Equal(DateTimeKind.Utc, decoded.CreatedAtUtc.Kind);
				Assert.Equal(snapshotId, decoded.SnapshotId);
			}
			await AssertReadAsync(services, snapshot);
			Assert.Equal(1, probe.PayloadReads);
			Assert.Equal(2, probe.VisibilityReads);
			TimeSpan? ttl = await database.KeyTimeToLiveAsync(RedisNetworkProcess.Key(snapshotId));
			Assert.InRange(ttl!.Value.TotalMilliseconds, 1, 30_000);
			output.WriteLine($"Cold miss→hit: heavy PG SELECTs=1, expiry SELECTs=2; wire PTTL={ttl.Value.TotalMilliseconds:0}ms≤30000ms.");

			await Task.Delay(TimeSpan.FromSeconds(31.2));
			Assert.False(await database.KeyExistsAsync(RedisNetworkProcess.Key(snapshotId)));
			await AssertReadAsync(services, snapshot);
			Assert.Equal(2, probe.PayloadReads);
			output.WriteLine("Redis-native key expiry confirmed after31.2s real wait; next read loaded real PostgreSQL.");

			foreach (byte[] invalid in Corruptions(snapshot))
			{
				int before = probe.PayloadReads;
				await database.StringSetAsync(RedisNetworkProcess.Key(snapshotId), invalid, TimeSpan.FromSeconds(30));
				await AssertReadAsync(services, snapshot);
				Assert.Equal(before + 1, probe.PayloadReads);
				RedisValue restored = await database.StringGetAsync(RedisNetworkProcess.Key(snapshotId));
				Assert.InRange(((byte[])restored!).Length, 1, 1024 * 1024);
			}
			output.WriteLine("Actual malformed/wrong-ID/expired-envelope/oversized wire entries reload exact PG payload.");
			await AssertParentCutoffAsync(postgres, redis, database, shortId);
			await AssertAuthorityFailureAsync(redis, snapshotId);

			await redis.StopAsync();
			var watch = Stopwatch.StartNew();
			await AssertReadAsync(services, snapshot).WaitAsync(TimeSpan.FromSeconds(6));
			output.WriteLine($"Owned Redis SIGTERM outage: PG fallback returned exact DTO in{watch.Elapsed.TotalMilliseconds:0}ms.");
			int initialReads = probe.PayloadReads;
			probe.HoldPayloadReads();
			Task[] reads = Enumerable.Range(0, 24).Select(_ => AssertReadAsync(services, snapshot)).ToArray();
			try
			{
				await probe.EightEntered.WaitAsync(TimeSpan.FromSeconds(10));
				Assert.Equal(8, probe.PayloadReads - initialReads);
				Assert.Equal(8, probe.MaximumPayloadReads);
			}
			finally
			{
				probe.ReleasePayloadReads();
				await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(20));
			}
			Assert.Equal(24, probe.PayloadReads - initialReads);
			Assert.Equal(8, probe.MaximumPayloadReads);
			output.WriteLine("24 actual PG-backed scoped outage reads completed; max admitted heavy SQL=8, one shared production limiter.");

			await redis.StartAsync();
			await WaitConnectedAsync(database);
			Assert.NotEqual(firstRunId, await redis.ReadRunIdAsync());
			int beforeRecovery = probe.PayloadReads;
			await AssertReadAsync(services, snapshot);
			await AssertReadAsync(services, snapshot);
			Assert.Equal(beforeRecovery + 1, probe.PayloadReads);
			await database.KeyDeleteAsync([RedisNetworkProcess.Key(snapshotId), RedisNetworkProcess.Key(shortId)]);
			output.WriteLine("Same production multiplexer reconnected to new owned run ID; recovery miss→hit PASS. Only exact fixture keys deleted.");
			await redis.StopAsync();
			await redis.AssertStoppedAsync();
			output.WriteLine("Owned Redis stopped: no Linux listener/Windows Redis reply. No services/user DB/providers/FLUSH changed.");
		}
		finally
		{
			await postgres.DisposeAsync();
		}
	}

	private static ServiceProvider Services(string postgres, string redis, RedisNetworkSqlProbe probe, TimeProvider clock)
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddSingleton(clock);
		services.AddDbContext<TrendsDbContext>(options => options.UseNpgsql(postgres).AddInterceptors(probe));
		services.AddTrendsSnapshotCache(redis);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	private static async Task ValidateOwnedPostgresAsync(string repository)
	{
		string? configured = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_TEST_CONNECTION");
		Assert.False(string.IsNullOrWhiteSpace(configured));
		var connectionString = new NpgsqlConnectionStringBuilder(configured);
		Assert.Equal("127.0.0.1", connectionString.Host);
		Assert.Equal(51467, connectionString.Port);
		Assert.Equal("trends_task76", connectionString.Username);
		Assert.Equal("postgres", connectionString.Database);
		using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(repository,
			"artifacts", "verification", "task76", "disposable-pg.json")));
		await using var connection = new NpgsqlConnection(configured);
		await connection.OpenAsync();
		await using var command = new NpgsqlCommand("SELECT current_database(),current_user,inet_server_port(),current_setting('data_directory')", connection);
		await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());
		Assert.Equal("postgres", reader.GetString(0));
		Assert.Equal("trends_task76", reader.GetString(1));
		Assert.Equal(51467, reader.GetInt32(2));
		Assert.Equal(Path.GetFullPath(manifest.RootElement.GetProperty("Cluster").GetString()!), Path.GetFullPath(reader.GetString(3)));
	}

	private static async Task WaitConnectedAsync(IDatabase database)
	{
		DateTime until = DateTime.UtcNow.AddSeconds(12);
		while (true)
		{
			try
			{
				await database.PingAsync().WaitAsync(TimeSpan.FromSeconds(2));
				return;
			}
			catch (Exception exception) when (exception is RedisException or TimeoutException && DateTime.UtcNow < until)
			{
				await Task.Delay(100);
			}
		}
	}

	private static async Task AssertReadAsync(ServiceProvider services, AnalysisSnapshotDto expected)
	{
		await using AsyncServiceScope scope = services.CreateAsyncScope();
		AnalysisSnapshotDto? actual = await scope.ServiceProvider.GetRequiredService<ISnapshotStore>().ReadAsync(expected.SnapshotId, default);
		Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
	}

	private static AnalysisSnapshotDto Snapshot(Guid id)
	{
		DateTime now = UtcNow();
		return new(id, "synthetic-network-task86", now, now.AddDays(-7), now,
			[new(1, "synthetic Redis network fixture", "fixture", null, null, null, null, null,
				0.1234567890123456789012345678m, null, "insufficient_history", "low")],
			new("fixture-only", ["preserved-scale"], ["synthetic"], []));
	}

	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);

	private static async Task SeedAsync(PostgresFixture fixture, AnalysisSnapshotDto snapshot, DateTime expiry)
	{
		await using TrendsDbContext context = fixture.CreateContext();
		context.AnalysisSnapshots.Add(new AnalysisSnapshotRow
		{
			SnapshotId = snapshot.SnapshotId, AlgorithmVersion = snapshot.AlgorithmVersion, CreatedAtUtc = snapshot.CreatedAtUtc,
			PeriodStartUtc = snapshot.PeriodStartUtc, PeriodEndUtc = snapshot.PeriodEndUtc,
			GamesJson = JsonSerializer.Serialize(snapshot), InputsJson = "{}", PersistedAtUtc = UtcNow(), ExpiresAtUtc = expiry
		});
		await context.SaveChangesAsync();
	}

	private static IEnumerable<byte[]> Corruptions(AnalysisSnapshotDto snapshot)
	{
		var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		yield return Encoding.UTF8.GetBytes("{malformed");
		yield return JsonSerializer.SerializeToUtf8Bytes(new { expiresAtUtc = UtcNow().AddSeconds(30), snapshot = snapshot with { SnapshotId = Guid.NewGuid() } }, options);
		yield return JsonSerializer.SerializeToUtf8Bytes(new { expiresAtUtc = UtcNow().AddSeconds(-1), snapshot }, options);
		yield return new byte[1024 * 1024 + 1];
	}

	private async Task AssertParentCutoffAsync(PostgresFixture fixture, RedisNetworkProcess redis, IDatabase database, Guid id)
	{
		AnalysisSnapshotDto snapshot = Snapshot(id);
		DateTime expiry = UtcNow().AddSeconds(3);
		await SeedAsync(fixture, snapshot, expiry);
		await using ServiceProvider live = Services(fixture.ConnectionString, redis.ConnectionString, new(), TimeProvider.System);
		await AssertReadAsync(live, snapshot);
		TimeSpan? ttl = await database.KeyTimeToLiveAsync(RedisNetworkProcess.Key(id));
		Assert.InRange(ttl!.Value.TotalMilliseconds, 1, 3000);
		RedisValue payload = await database.StringGetAsync(RedisNetworkProcess.Key(id));
		await database.StringSetAsync(RedisNetworkProcess.Key(id), payload, TimeSpan.FromSeconds(30));
		Assert.True(await database.KeyExistsAsync(RedisNetworkProcess.Key(id)));
		await using ServiceProvider cutoff = Services(fixture.ConnectionString, redis.ConnectionString, new(), new FixedClock(expiry));
		await using AsyncServiceScope scope = cutoff.CreateAsyncScope();
		Assert.Null(await scope.ServiceProvider.GetRequiredService<ISnapshotStore>().ReadAsync(id, default));
		Assert.False(await database.KeyExistsAsync(RedisNetworkProcess.Key(id)));
		output.WriteLine("Real PG parent expiry caps wire TTL≤3s; exact authority cutoff hides/deletes an otherwise live Redis key.");
	}

	private static async Task AssertAuthorityFailureAsync(RedisNetworkProcess redis, Guid snapshotId)
	{
		// A deliberately non-PostgreSQL owned socket rejects only this client. The actual PG cluster is not stopped.
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		try
		{
			int port = ((IPEndPoint)listener.LocalEndpoint).Port;
			Task<TcpClient> accept = listener.AcceptTcpClientAsync();
			string unavailable = $"Host=127.0.0.1;Port={port};Database=fixture_unavailable;Username=fixture;SSL Mode=Disable;Timeout=1;Pooling=false";
			await using ServiceProvider services = Services(unavailable, redis.ConnectionString, new(), TimeProvider.System);
			Task read = AssertReadAsync(services, Snapshot(snapshotId));
			using TcpClient rejected = await accept.WaitAsync(TimeSpan.FromSeconds(3));
			rejected.Dispose();
			InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => read);
			Assert.IsType<NpgsqlException>(failure.InnerException);
		}
		finally
		{
			listener.Stop();
		}
	}

	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}
