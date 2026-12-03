extern alias worker;

using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Application.Discovery;
using Xunit;
using DiscoveryPeriodicWorker = worker::Roblox.Trends.Worker.DiscoveryPeriodicWorker;
using PeriodicResearchSettings = worker::Roblox.Trends.Worker.PeriodicResearchSettings;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DiscoveryBootstrapWorkerTests
{
	private static readonly DateTime s_start = new(2026, 10, 23, 0, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void ExistingTwoArgumentSettingsKeepBootstrapDisabled()
	{
		var settings = new PeriodicResearchSettings(new(false, false, false, [], 0), false);
		Assert.Null(settings.BootstrapSearch);
		Assert.False(settings.AnyEnabled);
	}

	[Fact]
	public void BootstrapConfigurationRegistersFutureAndExpiredLoopsWithoutEnablingRegularSearch()
	{
		PeriodicResearchSettings settings = Read();
		Assert.True(settings.AnyDiscovery);
		Assert.True(settings.AnyEnabled);
		Assert.False(settings.Discovery.SearchEnabled);
		var bootstrap = Assert.IsType<DiscoveryBootstrapConfiguration>(settings.BootstrapSearch);
		Assert.Equal(s_start, bootstrap.StartedAtUtc);
		Assert.Equal(s_start.AddDays(1), bootstrap.EndsAtUtc);
		Assert.Equal(new[] { "Obby", "Tycoon" }, bootstrap.Queries);
		Assert.Equal(2500, bootstrap.MaximumCatalogGames);
		Assert.Equal(2, bootstrap.PagesPerQuery);
	}

	[Theory]
	[InlineData("StartedAtUtc", "2026-10-23T00:00:00")]
	[InlineData("StartedAtUtc", "2026-10-23T00:00:00+03:00")]
	[InlineData("EndsAtUtc", "2026-10-24T00:00:01Z")]
	[InlineData("EndsAtUtc", "2026-10-23T00:00:00Z")]
	[InlineData("Queries", "")]
	[InlineData("PagesPerQuery", "3")]
	[InlineData("MaximumCatalogGames", "3001")]
	public void InvalidTimeboxOrPoolCannotActivate(string key, string value) =>
		Assert.ThrowsAny<Exception>(() => Read((key, value)));

	[Fact]
	public void BootstrapRequiresSharedBudgetEvenWhenRegularSourcesAreDisabled() =>
		Assert.Throws<InvalidOperationException>(() => Read(("budget", "false")));

	[Fact]
	public async Task BootstrapClaimsOnlyItsExactPlanAndStopsAtCatalogTarget()
	{
		var clock = new MutableClock(s_start.AddHours(1));
		var counter = new Counter { Value = 2499 };
		var queue = new QueueSpy();
		await RunAsync(Read(), clock, counter, queue, () => queue.Claims.Count >= 2);
		string expected = DiscoveryBootstrapPolicy.CreatePlan(Read().BootstrapSearch!).PlanKey;
		Assert.All(queue.Claims, claim => Assert.Equal((expected, "roblox_search"), claim));
		Assert.Equal(0, queue.FamilyClaims);

		counter.Value = 2500;
		queue.Claims.Clear();
		int reads = counter.Reads;
		await RunAsync(Read(), clock, counter, queue, () => counter.Reads >= reads + 2);
		Assert.Empty(queue.Claims);
	}

	[Theory]
	[InlineData(-1)]
	[InlineData(24)]
	[InlineData(48)]
	public async Task BootstrapNeverClaimsBeforeStartOrAtOrAfterDeadline(int hours)
	{
		var clock = new MutableClock(s_start.AddHours(hours));
		var counter = new Counter();
		var queue = new QueueSpy();
		await RunAsync(Read(), clock, counter, queue, null);
		Assert.Empty(queue.Claims);
		Assert.Equal(0, counter.Reads);
		Assert.Equal(0, queue.FamilyClaims);
	}

	[Fact]
	public async Task DeadlineCrossedDuringCatalogReadPreventsClaim()
	{
		var clock = new MutableClock(s_start.AddDays(1).AddSeconds(-1));
		var counter = new Counter { AfterRead = () => clock.UtcNow = s_start.AddDays(1) };
		var queue = new QueueSpy();
		await RunAsync(Read(), clock, counter, queue, () => counter.Reads > 0);
		Assert.Empty(queue.Claims);
	}

	[Fact]
	public async Task RegularSearchContinuesAfterBootstrapExpiresOnlyWhenExplicitlyEnabled()
	{
		var clock = new MutableClock(s_start.AddDays(1).AddHours(2));
		PeriodicResearchSettings settings = Read() with { Discovery = new(true, false, false, ["Regular"], 0) };
		var queue = new QueueSpy();
		await RunAsync(settings, clock, new Counter(), queue, () => queue.Claims.Count >= 2);
		string[] expected = PeriodicDiscoveryPolicy.ActivePlans("roblox_search", settings.Discovery, clock.UtcNow)
			.Select(plan => plan.PlanKey).ToArray();
		Assert.All(queue.Claims, claim => Assert.Contains(claim.Key, expected));
		Assert.Equal(0, queue.FamilyClaims);
	}

	private static PeriodicResearchSettings Read(params (string Key, string Value)[] changes)
	{
		var values = new Dictionary<string, string?>
		{
			["Roblox:SharedBudget:Enabled"] = "true",
			["Worker:ResearchSchedule:BootstrapSearch:Enabled"] = "true",
			["Worker:ResearchSchedule:BootstrapSearch:StartedAtUtc"] = "2026-10-23T00:00:00Z",
			["Worker:ResearchSchedule:BootstrapSearch:EndsAtUtc"] = "2026-10-24T00:00:00+00:00",
			["Worker:ResearchSchedule:BootstrapSearch:Queries"] = "Obby;Tycoon"
		};
		foreach (var (key, value) in changes)
		{
			values[key == "budget" ? "Roblox:SharedBudget:Enabled" : "Worker:ResearchSchedule:BootstrapSearch:" + key] = value;
		}
		return PeriodicResearchSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), Settings("scheduler"));
	}

	private static WorkerSettings Settings(string role) => new(role, "roblox", TimeSpan.FromMilliseconds(5),
		TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(5));

	private static async Task RunAsync(PeriodicResearchSettings settings, MutableClock clock, Counter counter,
		QueueSpy queue, Func<bool>? finished)
	{
		var services = new ServiceCollection();
		services.AddSingleton<IDiscoveryWorkQueue>(queue);
		services.AddSingleton<IDiscoveryBootstrapCatalogCounter>(counter);
		await using var provider = services.BuildServiceProvider();
		var heartbeat = new WorkerHeartbeatState(clock);
		using var worker = new DiscoveryPeriodicWorker(provider.GetRequiredService<IServiceScopeFactory>(), settings,
			Settings("collection"), heartbeat, clock, NullLogger<DiscoveryPeriodicWorker>.Instance);
		try
		{
			await worker.StartAsync(default);
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
			if (finished is null)
			{
				await Task.Delay(30, timeout.Token);
				Assert.NotNull(heartbeat.Read().CycleUtc);
			}
			else
			{
				while (finished() == false)
				{
					await Task.Delay(5, timeout.Token);
				}
			}
		}
		finally
		{
			await worker.StopAsync(default);
		}
		Assert.Null(heartbeat.Read().ErrorCode);
	}

	private sealed class MutableClock(DateTime now) : TimeProvider
	{
		public DateTime UtcNow { get; set; } = now;
		public override DateTimeOffset GetUtcNow() => new(UtcNow);
	}

	private sealed class Counter : IDiscoveryBootstrapCatalogCounter
	{
		public long Value;
		public int Reads;
		public Action? AfterRead;
		public Task<long> CountLiveUniverseIdsAsync(CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref Reads);
			AfterRead?.Invoke();
			return Task.FromResult(Value);
		}
	}

	private sealed class QueueSpy : IDiscoveryWorkQueue
	{
		public ConcurrentQueue<(string Key, string Source)> Claims { get; } = new();
		public int FamilyClaims;
		public Task<DiscoveryWorkLease?> ClaimPlanAsync(string planKey, string sourceId, string owner,
			TimeSpan leaseDuration, CancellationToken cancellationToken)
		{
			Claims.Enqueue((planKey, sourceId));
			return Task.FromResult<DiscoveryWorkLease?>(null);
		}
		public Task<DiscoveryWorkLease?> ClaimAsync(string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref FamilyClaims);
			throw new InvalidOperationException("Family-wide claims are forbidden.");
		}
		public Task<DiscoveryEnqueueResult> EnqueueAsync(DiscoveryWorkRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<DiscoveryCommitResult> CompletePageAsync(DiscoveryWorkLease lease, DiscoveryPageResult result, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<int> ProcessPendingPathReplaysAsync(int maximumPaths, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<DiscoveryPermit> ReservePermitAsync(DiscoveryRouteBudget budget, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task DeferRouteAsync(string routeKey, string scopeKey, TimeSpan retryAfter, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<DiscoveryPlanStatus?> ReadPlanStatusAsync(string planKey, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
