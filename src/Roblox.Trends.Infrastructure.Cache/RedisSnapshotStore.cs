using System.Text.Json;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using StackExchange.Redis;

namespace Roblox.Trends.Infrastructure.Cache;

public sealed class RedisSnapshotStore(
	ISnapshotStore inner,
	ISnapshotVisibilityReader visibility,
	IRedisSnapshotCache cache,
	SnapshotFallbackLimiter fallbackLimiter,
	TimeProvider timeProvider,
	ILogger<RedisSnapshotStore> logger) : ISnapshotStore
{
	private const int MaximumPayloadBytes = 1024 * 1024;
	private static readonly TimeSpan s_freshness = TimeSpan.FromSeconds(30);
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string key = GetKey(snapshotId);
		DateTime? rowExpiresAtUtc = await visibility.GetExpiresAtUtcAsync(snapshotId, cancellationToken);
		if (rowExpiresAtUtc is null || rowExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime)
		{
			await TryDeleteAsync(key, cancellationToken);
			return null;
		}

		AnalysisSnapshotDto? cached = await TryReadCacheAsync(key, snapshotId, rowExpiresAtUtc.Value, cancellationToken);
		if (rowExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime)
		{
			await TryDeleteAsync(key, cancellationToken);
			return null;
		}

		if (cached is not null)
		{
			return cached;
		}

		AnalysisSnapshotDto? snapshot = await fallbackLimiter.ExecuteAsync(
			token => inner.ReadAsync(snapshotId, token), cancellationToken);
		DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
		if (snapshot is null || rowExpiresAtUtc <= nowUtc)
		{
			await TryDeleteAsync(key, cancellationToken);
			return null;
		}

		DateTime cacheExpiresAtUtc = new[] { rowExpiresAtUtc.Value, nowUtc.Add(s_freshness) }.Min();
		byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new CachedSnapshot(cacheExpiresAtUtc, snapshot), s_jsonOptions);
		if (payload.Length <= MaximumPayloadBytes)
		{
			await TryWriteCacheAsync(key, payload, cacheExpiresAtUtc - nowUtc, cancellationToken);
		}

		return rowExpiresAtUtc > timeProvider.GetUtcNow().UtcDateTime ? snapshot : null;
	}

	public async Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto snapshot,
		DateTime inputsExpireAtUtc, string inputsJson, CancellationToken cancellationToken)
	{
		bool saved = await inner.SaveAndCompleteAsync(jobId, leaseToken, snapshot, inputsExpireAtUtc, inputsJson, cancellationToken);
		if (saved)
		{
			// The commit has succeeded; a disconnected caller cannot turn best-effort invalidation into a failed save.
			await TryDeleteAsync(GetKey(snapshot.SnapshotId), CancellationToken.None);
		}

		return saved;
	}

	private async Task<AnalysisSnapshotDto?> TryReadCacheAsync(string key, Guid snapshotId, DateTime rowExpiresAtUtc, CancellationToken cancellationToken)
	{
		try
		{
			byte[]? payload = await cache.GetAsync(key, cancellationToken);
			if (payload is null || payload.Length > MaximumPayloadBytes)
			{
				return null;
			}

			CachedSnapshot? entry = JsonSerializer.Deserialize<CachedSnapshot>(payload, s_jsonOptions);
			if (entry is null || entry.ExpiresAtUtc.Kind != DateTimeKind.Utc ||
				entry.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || entry.ExpiresAtUtc > rowExpiresAtUtc ||
				entry.Snapshot is not { } snapshot || snapshot.SnapshotId != snapshotId ||
				string.IsNullOrWhiteSpace(snapshot.AlgorithmVersion) || snapshot.Games is null || snapshot.Games.Count > 500 ||
				snapshot.CreatedAtUtc.Kind != DateTimeKind.Utc || snapshot.PeriodStartUtc.Kind != DateTimeKind.Utc ||
				snapshot.PeriodEndUtc.Kind != DateTimeKind.Utc || snapshot.PeriodStartUtc > snapshot.PeriodEndUtc)
			{
				return null;
			}

			return snapshot;
		}
		catch (JsonException)
		{
			return null;
		}
		catch (Exception exception) when (IsCacheFailure(exception))
		{
			LogCacheFailure("read", exception);
			return null;
		}
	}

	private async Task TryWriteCacheAsync(string key, byte[] payload, TimeSpan timeToLive, CancellationToken cancellationToken)
	{
		try
		{
			await cache.SetAsync(key, payload, timeToLive, cancellationToken);
		}
		catch (Exception exception) when (IsCacheFailure(exception))
		{
			LogCacheFailure("write", exception);
		}
	}

	private async Task TryDeleteAsync(string key, CancellationToken cancellationToken)
	{
		try
		{
			await cache.DeleteAsync(key, cancellationToken);
		}
		catch (Exception exception) when (IsCacheFailure(exception))
		{
			LogCacheFailure("delete", exception);
		}
	}

	private void LogCacheFailure(string operation, Exception exception) =>
		logger.LogDebug("Snapshot cache {Operation} failed with {ErrorType}.", operation, exception.GetType().Name);

	private static bool IsCacheFailure(Exception exception) => exception is RedisException or TimeoutException or IOException;

	private static string GetKey(Guid snapshotId) => $"roblox:trends:v1:snapshots:{snapshotId:D}";

	private sealed record CachedSnapshot(DateTime ExpiresAtUtc, AnalysisSnapshotDto Snapshot);
}
