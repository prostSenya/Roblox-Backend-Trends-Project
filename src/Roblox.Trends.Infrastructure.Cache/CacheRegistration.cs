using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Infrastructure.Persistence;
using StackExchange.Redis;

namespace Roblox.Trends.Infrastructure.Cache;

public static class CacheRegistration
{
	/// <summary>Call after AddTrendsPersistence; PostgreSQL remains authoritative for visibility and snapshot data.</summary>
	public static IServiceCollection AddTrendsSnapshotCache(this IServiceCollection services, string redisConnection)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(redisConnection);
		ConfigurationOptions options = ConfigurationOptions.Parse(redisConnection);
		options.AbortOnConnectFail = false;
		options.ConnectTimeout = 1000;
		options.SyncTimeout = 1000;
		options.AsyncTimeout = 1000;
		options.ConnectRetry = 0;
		options.BacklogPolicy = BacklogPolicy.FailFast;
		options.IncludeDetailInExceptions = false;
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
		services.TryAddSingleton<IRedisSnapshotCache, RedisSnapshotCache>();
		services.TryAddSingleton<SnapshotFallbackLimiter>();
		services.TryAddScoped<PostgresSnapshotStore>();
		services.TryAddScoped<ISnapshotVisibilityReader, PostgresSnapshotVisibilityReader>();
		services.AddScoped<ISnapshotStore>(provider => new RedisSnapshotStore(
			provider.GetRequiredService<PostgresSnapshotStore>(),
			provider.GetRequiredService<ISnapshotVisibilityReader>(),
			provider.GetRequiredService<IRedisSnapshotCache>(),
			provider.GetRequiredService<SnapshotFallbackLimiter>(),
			provider.GetRequiredService<TimeProvider>(),
			provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RedisSnapshotStore>>()));
		return services;
	}
}
