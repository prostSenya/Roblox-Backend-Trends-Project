using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Roblox.Trends.Infrastructure.Persistence;

internal static class PostgresCommands
{
	public static async Task<NpgsqlCommand> CreateAsync(TrendsDbContext db, string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
	{
		await db.Database.OpenConnectionAsync(cancellationToken);
		var command = ((NpgsqlConnection)db.Database.GetDbConnection()).CreateCommand();
		command.CommandText = sql;
		command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;
		foreach (var (name, value) in parameters)
		{
			if (value is null)
			{
				command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Unknown) { Value = DBNull.Value });
			}
			else
			{
				command.Parameters.AddWithValue(name, value);
			}
		}

		return command;
	}
}
