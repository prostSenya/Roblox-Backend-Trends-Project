using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Roblox.Trends.Cache.Tests;

internal sealed class RedisNetworkSqlProbe : DbCommandInterceptor
{
	private TaskCompletionSource? _release;
	private TaskCompletionSource? _eightEntered;
	private int _payloadReads;
	private int _visibilityReads;
	private int _activePayloadReads;
	private int _maximumPayloadReads;

	public int PayloadReads => Volatile.Read(ref _payloadReads);
	public int VisibilityReads => Volatile.Read(ref _visibilityReads);
	public int MaximumPayloadReads => Volatile.Read(ref _maximumPayloadReads);
	public Task EightEntered => _eightEntered!.Task;

	public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
		CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
	{
		if (IsPayload(command))
		{
			Interlocked.Increment(ref _payloadReads);
			int active = Interlocked.Increment(ref _activePayloadReads);
			int previous;
			do
			{
				previous = Volatile.Read(ref _maximumPayloadReads);
			} while (active > previous && Interlocked.CompareExchange(ref _maximumPayloadReads, active, previous) != previous);
			if (active == 8)
			{
				_eightEntered?.TrySetResult();
			}
			if (_release is not null)
			{
				await _release.Task.WaitAsync(cancellationToken);
			}
		}
		else if (command.CommandText.Contains("analysis_snapshots", StringComparison.Ordinal))
		{
			Interlocked.Increment(ref _visibilityReads);
		}
		return result;
	}

	public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
		DbDataReader result, CancellationToken cancellationToken = default)
	{
		if (IsPayload(command))
		{
			Interlocked.Decrement(ref _activePayloadReads);
		}
		return ValueTask.FromResult(result);
	}

	public void HoldPayloadReads()
	{
		_maximumPayloadReads = 0;
		_release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		_eightEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	public void ReleasePayloadReads() => _release?.TrySetResult();

	private static bool IsPayload(DbCommand command) =>
		command.CommandText.Contains("analysis_snapshots", StringComparison.Ordinal)
		&& command.CommandText.Contains("games_json", StringComparison.Ordinal);
}
