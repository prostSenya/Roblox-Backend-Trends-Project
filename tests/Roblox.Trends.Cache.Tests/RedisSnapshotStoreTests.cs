using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Cache;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Cache.Tests;

public sealed class RedisSnapshotStoreTests
{
	[Fact]
	public void RegistrationDecoratesPersistenceWithoutADependencyCycleAndSharesOnlyTheLimiter()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
		services.AddLogging();
		services.AddSingleton<IRedisSnapshotCache>(new FakeCache());
		services.AddSingleton<ISnapshotVisibilityReader>(new FakeVisibility());
		services.AddTrendsPersistence("Host=localhost;Database=cache_tests;Username=cache_tests;Timeout=1");
		services.AddTrendsSnapshotCache("localhost:6379");
		using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
		{
			ValidateScopes = true,
			ValidateOnBuild = true
		});
		using IServiceScope firstScope = provider.CreateScope();
		using IServiceScope secondScope = provider.CreateScope();

		ISnapshotStore first = firstScope.ServiceProvider.GetRequiredService<ISnapshotStore>();

		Assert.IsType<RedisSnapshotStore>(first);
		Assert.Same(first, firstScope.ServiceProvider.GetRequiredService<ISnapshotStore>());
		Assert.NotSame(first, secondScope.ServiceProvider.GetRequiredService<ISnapshotStore>());
		Assert.IsType<PostgresSnapshotStore>(firstScope.ServiceProvider.GetRequiredService<PostgresSnapshotStore>());
		Assert.Same(firstScope.ServiceProvider.GetRequiredService<SnapshotFallbackLimiter>(),
			secondScope.ServiceProvider.GetRequiredService<SnapshotFallbackLimiter>());
	}

	[Fact]
	public async Task CacheAsidePreservesExplanationAndDecimalPrecisionAsync()
	{
		using var fixture = new Fixture();

		AnalysisSnapshotDto? first = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);
		AnalysisSnapshotDto? second = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, first);
		Assert.NotNull(first);
		Assert.NotNull(second);
		Assert.Equal(first.SnapshotId, second.SnapshotId);
		Assert.Equal(first.Games[0].GrowthScore, second.Games[0].GrowthScore);
		Assert.NotNull(second.Explanation);
		Assert.Equal(first.Explanation!.Normalization, second.Explanation.Normalization);
		Assert.Equal(first.Explanation.ComparisonDimensions, second.Explanation.ComparisonDimensions);
		Assert.Equal(first.Explanation.Limitations, second.Explanation.Limitations);
		Assert.Equal(1, fixture.Inner.ReadCalls);
		Assert.Equal(2, fixture.Visibility.ReadCalls);
		Assert.EndsWith(fixture.Snapshot.SnapshotId.ToString("D"), fixture.Cache.LastKey);
	}

	[Theory]
	[InlineData(5, 5)]
	[InlineData(30, 30)]
	[InlineData(120, 30)]
	public async Task CacheTtlCannotExceedThirtySecondsOrActualInputBoundExpiryAsync(int expiresInSeconds, int expectedTtlSeconds)
	{
		using var fixture = new Fixture();
		fixture.Visibility.ExpiresAtUtc = fixture.Clock.NowUtc.AddSeconds(expiresInSeconds);

		await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Equal(TimeSpan.FromSeconds(expectedTtlSeconds), fixture.Cache.LastTimeToLive);
		using var document = JsonDocument.Parse(Assert.IsType<byte[]>(fixture.Cache.Payload));
		DateTime cachedExpiry = document.RootElement.GetProperty("expiresAtUtc").GetDateTime();
		Assert.Equal(fixture.Clock.NowUtc.AddSeconds(expectedTtlSeconds), cachedExpiry);
	}

	[Fact]
	public async Task AHitCannotBypassExpiryEvenIfRedisHasNotEvictedItsPayloadAsync()
	{
		using var fixture = new Fixture();
		fixture.Visibility.ExpiresAtUtc = fixture.Clock.NowUtc.AddSeconds(5);
		await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);
		int cacheReadsBeforeExpiry = fixture.Cache.ReadCalls;
		fixture.Clock.Advance(TimeSpan.FromSeconds(5));

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Null(result);
		Assert.Null(fixture.Cache.Payload);
		Assert.Equal(cacheReadsBeforeExpiry, fixture.Cache.ReadCalls);
		Assert.Equal(1, fixture.Inner.ReadCalls);
		Assert.Equal(1, fixture.Cache.DeleteCalls);
	}

	[Fact]
	public async Task AnAbsentDatabaseRowHidesAnExistingCacheEntryAsync()
	{
		using var fixture = new Fixture();
		await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);
		fixture.Visibility.ExpiresAtUtc = null;

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Null(result);
		Assert.Null(fixture.Cache.Payload);
		Assert.Equal(1, fixture.Inner.ReadCalls);
		Assert.Equal(1, fixture.Cache.ReadCalls);
	}

	[Fact]
	public async Task PayloadExpiryIsCheckedIndependentlyOfTheAuthoritativeRowAsync()
	{
		using var fixture = new Fixture();
		await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);
		fixture.Clock.Advance(TimeSpan.FromSeconds(31));

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, result);
		Assert.Equal(2, fixture.Inner.ReadCalls);
		Assert.Equal(2, fixture.Cache.WriteCalls);
	}

	[Theory]
	[InlineData("{")]
	[InlineData("null")]
	[InlineData("{\"snapshot\":null}")]
	public async Task CorruptPayloadIsTreatedAsACacheMissAsync(string payload)
	{
		using var fixture = new Fixture();
		fixture.Cache.Payload = Encoding.UTF8.GetBytes(payload);

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, result);
		Assert.Equal(1, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task CachedExpiryCannotExtendTheActualRowExpiryAsync()
	{
		using var fixture = new Fixture();
		fixture.Cache.Payload = Envelope(fixture.Snapshot, fixture.Visibility.ExpiresAtUtc!.Value.AddDays(45));

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, result);
		Assert.Equal(1, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task AnotherSnapshotsPayloadCannotBeReturnedForTheRequestedIdAsync()
	{
		using var fixture = new Fixture();
		fixture.Cache.Payload = Envelope(fixture.Snapshot with { SnapshotId = Guid.NewGuid() }, fixture.Clock.NowUtc.AddSeconds(30));

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, result);
		Assert.Equal(1, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task OversizedCachedPayloadFallsBackWithoutParsingItAsync()
	{
		using var fixture = new Fixture();
		fixture.Cache.Payload = new byte[1024 * 1024 + 1];

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, result);
		Assert.Equal(1, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task AValidLargeDatabaseSnapshotIsReturnedWithoutCachingItAsync()
	{
		using var fixture = new Fixture();
		fixture.Inner.Snapshot = fixture.Snapshot with
		{
			Games = [fixture.Snapshot.Games[0] with { Name = new string('x', 1024 * 1024 + 1) }]
		};

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Inner.Snapshot, result);
		Assert.Equal(0, fixture.Cache.WriteCalls);
	}

	[Fact]
	public async Task CacheConnectionFailuresPreserveDatabaseResultsAsync()
	{
		using var fixture = new Fixture();
		fixture.Cache.Failure = new IOException("unavailable");

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Same(fixture.Snapshot, result);
		Assert.Equal(1, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task DatabaseVisibilityFailureCannotBeMaskedByAPreviousCacheHitAsync()
	{
		using var fixture = new Fixture();
		await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);
		fixture.Visibility.Failure = new IOException("database unavailable");

		await Assert.ThrowsAsync<IOException>(() => fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None));

		Assert.Equal(1, fixture.Cache.ReadCalls);
		Assert.Equal(1, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task DatabaseFallbackFailureIsNotConvertedToANotFoundResultAsync()
	{
		using var fixture = new Fixture();
		fixture.Inner.OnRead = _ => Task.FromException<AnalysisSnapshotDto?>(new IOException("database unavailable"));

		await Assert.ThrowsAsync<IOException>(() => fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None));
	}

	[Fact]
	public async Task ExpiryDuringTheCacheRequestStillHidesTheSnapshotAsync()
	{
		using var fixture = new Fixture();
		fixture.Visibility.ExpiresAtUtc = fixture.Clock.NowUtc.AddSeconds(1);
		fixture.Cache.Payload = Envelope(fixture.Snapshot, fixture.Visibility.ExpiresAtUtc.Value);
		fixture.Cache.OnRead = () => fixture.Clock.Advance(TimeSpan.FromSeconds(2));

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Null(result);
		Assert.Equal(0, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task ExpiryDuringTheDatabaseFallbackDoesNotCreateANewCacheEntryAsync()
	{
		using var fixture = new Fixture();
		fixture.Visibility.ExpiresAtUtc = fixture.Clock.NowUtc.AddSeconds(1);
		fixture.Inner.OnRead = _ =>
		{
			fixture.Clock.Advance(TimeSpan.FromSeconds(2));
			return Task.FromResult<AnalysisSnapshotDto?>(fixture.Snapshot);
		};

		AnalysisSnapshotDto? result = await fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None);

		Assert.Null(result);
		Assert.Equal(0, fixture.Cache.WriteCalls);
	}

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 0)]
	public async Task OnlyCommittedSavesInvalidateTheSnapshotCacheAsync(bool saveResult, int expectedDeletes)
	{
		using var fixture = new Fixture();
		fixture.Inner.SaveResult = saveResult;

		bool result = await fixture.Store.SaveAndCompleteAsync(Guid.NewGuid(), Guid.NewGuid(), fixture.Snapshot,
			fixture.Clock.NowUtc.AddDays(1), "{}", CancellationToken.None);

		Assert.Equal(saveResult, result);
		Assert.Equal(1, fixture.Inner.SaveCalls);
		Assert.Equal(expectedDeletes, fixture.Cache.DeleteCalls);
	}

	[Fact]
	public async Task InvalidationFailureCannotChangeAnAlreadyCommittedSaveAsync()
	{
		using var fixture = new Fixture();
		fixture.Cache.Failure = new IOException("unavailable");

		bool result = await fixture.Store.SaveAndCompleteAsync(Guid.NewGuid(), Guid.NewGuid(), fixture.Snapshot,
			fixture.Clock.NowUtc.AddDays(1), "{}", CancellationToken.None);

		Assert.True(result);
	}

	[Fact]
	public async Task CallerCancellationIsNotConvertedIntoACacheMissAsync()
	{
		using var fixture = new Fixture();
		using var cancellation = new CancellationTokenSource();
		fixture.Cache.OnRead = cancellation.Cancel;

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Store.ReadAsync(fixture.Snapshot.SnapshotId, cancellation.Token));
		Assert.Equal(0, fixture.Inner.ReadCalls);
	}

	[Fact]
	public async Task CacheOutageLimitsSimultaneousHeavyDatabaseReadsAcrossScopesAsync()
	{
		using var fixture = new Fixture();
		var firstEightStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int active = 0;
		int maximumActive = 0;
		fixture.Inner.OnRead = async cancellationToken =>
		{
			int current = Interlocked.Increment(ref active);
			int previous;
			do
			{
				previous = Volatile.Read(ref maximumActive);
			} while (current > previous && Interlocked.CompareExchange(ref maximumActive, current, previous) != previous);
			if (current == 8)
			{
				firstEightStarted.TrySetResult();
			}
			try
			{
				await release.Task.WaitAsync(cancellationToken);
				return fixture.Snapshot;
			}
			finally
			{
				Interlocked.Decrement(ref active);
			}
		};
		fixture.Cache.Failure = new IOException("unavailable");
		Task<AnalysisSnapshotDto?>[] requests = Enumerable.Range(0, 24)
			.Select(_ => fixture.CreateStore().ReadAsync(fixture.Snapshot.SnapshotId, CancellationToken.None)).ToArray();

		try
		{
			await firstEightStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal(8, fixture.Inner.ReadCalls);
		}
		finally
		{
			release.TrySetResult();
		}
		AnalysisSnapshotDto?[] results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.All(results, result => Assert.Same(fixture.Snapshot, result));
		Assert.Equal(8, maximumActive);
	}

	private static byte[] Envelope(AnalysisSnapshotDto snapshot, DateTime expiresAtUtc) =>
		JsonSerializer.SerializeToUtf8Bytes(new { expiresAtUtc, snapshot }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

	private sealed class Fixture : IDisposable
	{
		public Fixture()
		{
			Snapshot = new AnalysisSnapshotDto(Guid.NewGuid(), "test-v1", Clock.NowUtc, Clock.NowUtc.AddDays(-7), Clock.NowUtc,
				[new GameListItemDto(1, "Example", "Developer", null, null, null, 0, null,
					0.1234567890123456789012345678m, null, "insufficient_history", "low")],
				new AnalysisExplanationDto("within-scale", ["metricKey", "unitScale"], ["limited history"], []));
			Inner = new FakeStore { Snapshot = Snapshot };
			Visibility = new FakeVisibility { ExpiresAtUtc = Clock.NowUtc.AddDays(1) };
			Store = CreateStore();
		}

		public MutableClock Clock { get; } = new();
		public FakeCache Cache { get; } = new();
		public SnapshotFallbackLimiter Limiter { get; } = new();
		public FakeStore Inner { get; }
		public FakeVisibility Visibility { get; }
		public AnalysisSnapshotDto Snapshot { get; }
		public RedisSnapshotStore Store { get; }

		public RedisSnapshotStore CreateStore() => new(Inner, Visibility, Cache, Limiter, Clock, NullLogger<RedisSnapshotStore>.Instance);

		public void Dispose() => Limiter.Dispose();
	}

	private sealed class MutableClock : TimeProvider
	{
		public DateTime NowUtc { get; private set; } = new(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);
		public override DateTimeOffset GetUtcNow() => new(NowUtc);
		public void Advance(TimeSpan duration) => NowUtc = NowUtc.Add(duration);
	}

	private sealed class FakeCache : IRedisSnapshotCache
	{
		public byte[]? Payload { get; set; }
		public TimeSpan LastTimeToLive { get; private set; }
		public string? LastKey { get; private set; }
		public int ReadCalls { get; private set; }
		public int WriteCalls { get; private set; }
		public int DeleteCalls { get; private set; }
		public Exception? Failure { get; set; }
		public Action? OnRead { get; set; }

		public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
		{
			ReadCalls++;
			LastKey = key;
			OnRead?.Invoke();
			cancellationToken.ThrowIfCancellationRequested();
			return Failure is null ? Task.FromResult(Payload) : Task.FromException<byte[]?>(Failure);
		}

		public Task SetAsync(string key, byte[] value, TimeSpan timeToLive, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (Failure is not null)
			{
				return Task.FromException(Failure);
			}
			WriteCalls++;
			LastKey = key;
			Payload = value;
			LastTimeToLive = timeToLive;
			return Task.CompletedTask;
		}

		public Task DeleteAsync(string key, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (Failure is not null)
			{
				return Task.FromException(Failure);
			}
			DeleteCalls++;
			LastKey = key;
			Payload = null;
			return Task.CompletedTask;
		}
	}

	private sealed class FakeVisibility : ISnapshotVisibilityReader
	{
		public DateTime? ExpiresAtUtc { get; set; }
		public Exception? Failure { get; set; }
		public int ReadCalls { get; private set; }

		public Task<DateTime?> GetExpiresAtUtcAsync(Guid snapshotId, CancellationToken cancellationToken)
		{
			ReadCalls++;
			cancellationToken.ThrowIfCancellationRequested();
			return Failure is null ? Task.FromResult(ExpiresAtUtc) : Task.FromException<DateTime?>(Failure);
		}
	}

	private sealed class FakeStore : ISnapshotStore
	{
		private int _readCalls;
		public AnalysisSnapshotDto? Snapshot { get; set; }
		public int ReadCalls => Volatile.Read(ref _readCalls);
		public int SaveCalls { get; private set; }
		public bool SaveResult { get; set; } = true;
		public Func<CancellationToken, Task<AnalysisSnapshotDto?>>? OnRead { get; set; }

		public Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref _readCalls);
			cancellationToken.ThrowIfCancellationRequested();
			return OnRead?.Invoke(cancellationToken) ?? Task.FromResult(Snapshot);
		}

		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto snapshot,
			DateTime inputsExpireAtUtc, string inputsJson, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			SaveCalls++;
			return Task.FromResult(SaveResult);
		}
	}
}
