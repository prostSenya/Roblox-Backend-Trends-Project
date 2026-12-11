using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Roblox.Trends.Persistence.Tests;

// Uses the existing disposable database fixture. The SQL also refuses any other database name.
// This experiment does not register a new writer, reader, migration or worker.
public sealed class CompactHistoryStorageTests(CompactStorageLabFixture fixture, ITestOutputHelper output) : IClassFixture<CompactStorageLabFixture>
{
	[Fact]
	public async Task CompactProjectionPreservesEveryFieldMissingMetricsConflictsAndIndependentExpiry()
	{
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var transaction = await connection.BeginTransactionAsync();
		await CreateLabAsync(connection, transaction);
		await SeedAsync(connection, transaction, 4);
		await ExecuteAsync(connection, transaction, """
			DELETE FROM compact_history_lab.raw WHERE universe_id = 2 AND metric_key = 'favorites';
			INSERT INTO compact_history_lab.raw
			SELECT gen_random_uuid(), universe_id, persisted_at_utc, expires_at_utc,
			       repeat('A',64), repeat('B',64), source_id, external_entity_id, entity_kind,
			       metric_key, value + 1, unit_scale, window_start_utc, window_end_utc,
			       observed_at_utc, collected_at_utc, region, language, data_quality, provenance, adapter_version
			FROM compact_history_lab.raw WHERE universe_id = 3 AND metric_key = 'ccu';
			UPDATE compact_history_lab.raw SET region = 'EU' WHERE universe_id = 4 AND metric_key = 'ccu';
			UPDATE compact_history_lab.raw SET value = 0.5 WHERE universe_id = 4 AND metric_key = 'visits';
			UPDATE compact_history_lab.raw SET adapter_version = 'unknown-version' WHERE universe_id = 4 AND metric_key = 'favorites';
			SELECT compact_history_lab.pack();
			""");
		Assert.Equal(12L, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.raw"));
		Assert.Equal(2L, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.samples"));
		Assert.Equal(7L, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.fallback"));
		Assert.Equal(0L, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.round_trip_mismatches"));
		Assert.Equal(1L, await CountAsync(connection, transaction, """
			SELECT count(*) FROM compact_history_lab.samples WHERE universe_id = 2 AND (favorites).id IS NULL
			"""));
		Assert.Equal(1L, await CountAsync(connection, transaction, """
			SELECT count(*) FROM compact_history_lab.reconstructed WHERE universe_id = 1 AND metric_key = 'ccu' AND value = 0
			"""));
		Assert.Equal(1L, await CountAsync(connection, transaction, """
			SELECT count(*) FROM compact_history_lab.reconstructed WHERE universe_id = 1 AND metric_key = 'visits' AND value > 31000000000
			"""));
		// The same sample contains three different persisted/expiry timestamps.
		// At the exact expiry of Visits, only Favorites remains visible.
		Assert.Equal(1L, await CountAsync(connection, transaction, """
			SELECT count(*) FROM compact_history_lab.reconstructed
			WHERE universe_id = 1 AND persisted_at_utc <= timestamptz '2026-12-30 00:00:02+00'
			  AND expires_at_utc > timestamptz '2026-12-30 00:00:02+00' AND metric_key = 'favorites'
			"""));
		Assert.Equal(1L, await CountAsync(connection, transaction, """
			SELECT count(*) FROM compact_history_lab.reconstructed
			WHERE universe_id = 1 AND persisted_at_utc <= timestamptz '2026-12-30 00:00:02+00'
			  AND expires_at_utc > timestamptz '2026-12-30 00:00:02+00'
			"""));
		// Do not retain the experiment's synthetic data between tests.
		await transaction.RollbackAsync();
	}

	[Fact]
	public async Task MeasurePostgresStorageAndVerifyLosslessProjection()
	{
		// Small in ordinary test runs. Larger measurements are opt-in, local-only.
		string? configured = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_STORAGE_LAB_SAMPLES");
		int count = 1000;
		if (configured is not null && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out count)
			|| count is < 1 or > 5_000_000))
		{
			throw new InvalidOperationException("Storage lab sample count must be between 1 and 5000000.");
		}
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var transaction = await connection.BeginTransactionAsync();
		await CreateLabAsync(connection, transaction);
		var clock = Stopwatch.StartNew();
		await SeedAsync(connection, transaction, count);
		long seedMilliseconds = clock.ElapsedMilliseconds;
		clock.Restart();
		await ExecuteAsync(connection, transaction, "SELECT compact_history_lab.pack()");
		long packMilliseconds = clock.ElapsedMilliseconds;
		Assert.Equal((long)count * 3, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.raw"));
		Assert.Equal((long)count, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.samples"));
		Assert.Equal(0L, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.fallback"));
		Assert.Equal(0L, await CountAsync(connection, transaction, "SELECT count(*) FROM compact_history_lab.round_trip_mismatches"));
		await using var command = new NpgsqlCommand("""
			SELECT name, pg_table_size(name::regclass), pg_indexes_size(name::regclass), pg_total_relation_size(name::regclass)
			FROM (VALUES ('compact_history_lab.raw'), ('compact_history_lab.samples'), ('compact_history_lab.fallback')) t(name)
			""", connection, transaction);
		await using (var reader = await command.ExecuteReaderAsync())
		{
			output.WriteLine($"samples={count}; PostgreSQL={connection.PostgreSqlVersion}; seed_ms={seedMilliseconds}; pack_ms={packMilliseconds}");
			while (await reader.ReadAsync())
			{
				output.WriteLine($"{reader.GetString(0)}: table_bytes={reader.GetInt64(1)} index_bytes={reader.GetInt64(2)} total_bytes={reader.GetInt64(3)}");
			}
		}
		await transaction.RollbackAsync();
	}

	private static async Task CreateLabAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
	{
		await using var stream = typeof(CompactHistoryStorageTests).Assembly.GetManifestResourceStream("CompactRobloxHistoryLab.sql")
			?? throw new InvalidOperationException("Embedded storage lab SQL is missing.");
		using var reader = new StreamReader(stream);
		await ExecuteAsync(connection, transaction, await reader.ReadToEndAsync());
	}

	private static async Task SeedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, int count)
	{
		// Synthetic but representative dimensions, high Visits, nullable metrics tested separately.
		// The baseline copies actual legacy constraints/indexes, not observation event triggers.
		await using var command = new NpgsqlCommand("""
			INSERT INTO compact_history_lab.raw
			    (id, universe_id, persisted_at_utc, expires_at_utc, semantic_key, payload_hash,
			     source_id, external_entity_id, entity_kind, metric_key, value, unit_scale,
			     window_start_utc, window_end_utc, observed_at_utc, collected_at_utc,
			     region, language, data_quality, provenance, adapter_version)
			SELECT gen_random_uuid(), u, observed + m.offset_seconds * interval '1 second',
			       observed + m.offset_seconds * interval '1 second' + interval '1080 hours',
			       upper(encode(sha256(convert_to(i::text || ':' || m.metric, 'UTF8')), 'hex')),
			       upper(encode(sha256(convert_to(i::text || ':' || m.metric || ':payload', 'UTF8')), 'hex')),
			       'roblox', u::text, 'game', m.metric, m.val, m.unit,
			       observed, observed, observed, observed, NULL, NULL, 'observed',
			       json_build_object('url', 'https://games.roblox.com/v1/games?universeIds=' ||
			           (SELECT string_agg((10000000000::bigint + n)::text, ',') FROM generate_series(1,50) n),
			           'field', m.field, 'measurement', m.measurement, 'actualValue', m.val)::text,
			       'roblox-games-v1.0'
			FROM generate_series(1, @count) i
			CROSS JOIN LATERAL (SELECT 1 + (i-1)%1000 AS u,
			    timestamptz '2026-11-15 00:00:00+00' + ((i-1)/1000) * interval '5 minutes' AS observed) t
			CROSS JOIN LATERAL (VALUES
			    ('ccu','concurrent_players', (i-1)%100000::bigint,'playing','gauge',1),
			    ('visits','count',31000000000::bigint+i,'visits','cumulative',2),
			    ('favorites','count',1000::bigint+i,'favoritedCount','gauge',3)
			) m(metric,unit,val,field,measurement,offset_seconds)
			""", connection, transaction) { CommandTimeout = 3600 };
		command.Parameters.AddWithValue("count", count);
		await command.ExecuteNonQueryAsync();
	}

	private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
	{
		await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 3600 };
		await command.ExecuteNonQueryAsync();
	}

	private static async Task<long> CountAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
	{
		await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 3600 };
		return (long)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Missing count."));
	}
}

// Validate the same configuration used by PostgresFixture BEFORE it creates a database.
// A mistyped production address must not even start the disposable lab.
public sealed class CompactStorageLabFixture : IAsyncLifetime
{
	private readonly PostgresFixture _fixture = new();
	public string ConnectionString => _fixture.ConnectionString;

	public async Task InitializeAsync()
	{
		string? connection = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_TEST_CONNECTION");
		if (string.IsNullOrWhiteSpace(connection))
		{
			string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
				"RobloxTrends", "dev-state.json");
			if (File.Exists(path))
			{
				using var state = JsonDocument.Parse(await File.ReadAllTextAsync(path));
				connection = state.RootElement.GetProperty("ConnectionString").GetString();
			}
		}
		if (string.IsNullOrWhiteSpace(connection))
		{
			throw new InvalidOperationException("Configure a local PostgreSQL test connection first.");
		}
		var settings = new NpgsqlConnectionStringBuilder(connection);
		if (settings.Host is not ("localhost" or "127.0.0.1" or "::1"))
		{
			throw new InvalidOperationException("Run the storage lab only against a local test PostgreSQL server.");
		}
		await _fixture.InitializeAsync();
	}

	public Task DisposeAsync() => _fixture.DisposeAsync();
}
