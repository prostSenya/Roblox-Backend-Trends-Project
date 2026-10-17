using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
	private readonly string _databaseName = "trends_test_" + Guid.NewGuid().ToString("N");
	private string _adminConnection = string.Empty;
	private bool _created;

	public string ConnectionString { get; private set; } = string.Empty;

	public async Task InitializeAsync()
	{
		var connection = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_TEST_CONNECTION");
		if (string.IsNullOrWhiteSpace(connection))
		{
			var statePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxTrends", "dev-state.json");
			if (File.Exists(statePath))
			{
				using var state = JsonDocument.Parse(await File.ReadAllTextAsync(statePath));
				connection = state.RootElement.GetProperty("ConnectionString").GetString();
			}
		}
		if (string.IsNullOrWhiteSpace(connection))
		{
			throw new InvalidOperationException("Set ROBLOX_TRENDS_TEST_CONNECTION to a PostgreSQL connection with disposable database creation rights.");
		}
		ValidateDatabaseName();
		var builder = new NpgsqlConnectionStringBuilder(connection) { Database = "postgres" };
		_adminConnection = builder.ConnectionString;
		await using var admin = new NpgsqlConnection(_adminConnection);
		await admin.OpenAsync();
		await using var create = new NpgsqlCommand($"CREATE DATABASE {_databaseName}", admin);
		await create.ExecuteNonQueryAsync();
		_created = true;
		builder.Database = _databaseName;
		ConnectionString = builder.ConnectionString;
		await using var db = CreateContext();
		await db.Database.MigrateAsync();
	}

	public async Task DisposeAsync()
	{
		if (_created == false)
		{
			return;
		}
		ValidateDatabaseName();
		await using var admin = new NpgsqlConnection(_adminConnection);
		await admin.OpenAsync();
		await using var drop = new NpgsqlCommand($"DROP DATABASE {_databaseName} WITH (FORCE)", admin);
		await drop.ExecuteNonQueryAsync();
	}

	public TrendsDbContext CreateContext(TimeProvider? clock = null) => new(
		new DbContextOptionsBuilder<TrendsDbContext>().UseNpgsql(ConnectionString).EnableDetailedErrors().Options, clock ?? TimeProvider.System);

	public async Task ResetAsync()
	{
		await using var db = CreateContext();
		await db.Database.ExecuteSqlRawAsync("TRUNCATE roblox_discovery_runs, search_imports, snapshot_rows, export_jobs, game_observations, external_observations, classifications, notes, games, external_entities, analysis_snapshots, jobs CASCADE");
	}

	private void ValidateDatabaseName()
	{
		if (Regex.IsMatch(_databaseName, "^trends_test_[a-f0-9]{32}$") == false)
		{
			throw new InvalidOperationException("Disposable database name failed validation.");
		}
	}
}

