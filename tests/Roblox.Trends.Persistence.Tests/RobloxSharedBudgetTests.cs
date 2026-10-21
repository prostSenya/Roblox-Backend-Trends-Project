using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Sources;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class RobloxSharedBudgetTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SeparateHttpClientInstancesShareOnePgIntervalAndDoNotSendDeniedAttempt()
    {
        var settings = Config();
        using var provider = Services(settings);
        var sink = new CountingHandler(() => new HttpResponseMessage(HttpStatusCode.OK));
        using var first = Client(provider, settings, sink);
        // Different client/handler, same PG state and network host.
        using var second = Client(provider, settings, sink);
        using var accepted = await first.GetAsync("https://games.roblox.com/v1/games?universeIds=1");
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var error = await Assert.ThrowsAsync<RobloxSharedBudgetDeferredException>(async () =>
            await second.GetAsync("https://apis.roblox.com/explore-api/v1/get-sorts"));
        Assert.Equal("shared_rate_limited", error.ReasonCode);
        Assert.Equal(1, sink.Requests);
    }

    [Fact]
    public async Task Provider429ExtendsSharedCooldownForOtherRobloxRoutes()
    {
        var settings = Config();
        using var provider = Services(settings);
        var sink = new CountingHandler(() =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
            return response;
        });
        using var first = Client(provider, settings, sink);
        using var second = Client(provider, settings, sink);
        using var rejected = await first.GetAsync("https://games.roblox.com/v1/games?universeIds=1");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        var error = await Assert.ThrowsAsync<RobloxSharedBudgetDeferredException>(async () =>
            await second.GetAsync("https://apis.roblox.com/explore-api/v1/get-sorts"));
        Assert.Equal("shared_rate_limited", error.ReasonCode);
        Assert.Equal(1, sink.Requests);
    }

    [Fact]
    public async Task OptionalIconThrottlePreservesCompletedCoreCollectionAndStillBlocksTheNextSharedRequest()
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Roblox:SharedBudget:RequestsPerMinute"] = "24",
            ["Roblox:SharedBudget:MinimumIntervalMs"] = "1000"
        }).Build();
        using var provider = Services(settings);
        using var sink = new OptionalIconThrottleHandler();
        using var client = Client(provider, settings, sink);
        var adapter = new RobloxSourceAdapter(client, TimeProvider.System);
        await using var db = fixture.CreateContext();
        var queue = new PostgresJobQueue(db);
        Guid jobId = await queue.EnqueueAsync(new("collection", "{\"universeId\":123}", "roblox"), default);
        JobLease lease = (await queue.ClaimAsync(["collection"], "roblox", "optional-icon-fixture", TimeSpan.FromMinutes(2), default))!;
        Assert.True(await new CollectionJobHandler([adapter], new PostgresObservationStore(db), TimeProvider.System).ExecuteAsync(lease, default));
        Assert.Equal("completed", (await db.Jobs.AsNoTracking().SingleAsync(row => row.JobId == jobId)).Status);
        Assert.Equal(2, await db.GameObservations.CountAsync());
        Assert.Null((await db.Games.AsNoTracking().SingleAsync()).IconUrl);
        Assert.Equal(3, sink.Requests);
        Assert.Equal(1, sink.IconRequests);
        using var next = Client(provider, settings, sink);
        var cooldown = await Assert.ThrowsAsync<RobloxSharedBudgetDeferredException>(async () =>
            await next.GetAsync("https://games.roblox.com/v1/games?universeIds=123"));
        Assert.Equal("shared_rate_limited", cooldown.ReasonCode);
        Assert.Equal(3, sink.Requests);
    }

    [Fact]
    public async Task UnexpectedHostCannotBypassBudgetOrHitNetwork()
    {
        var settings = Config();
        using var provider = Services(settings);
        var sink = new CountingHandler(() => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = Client(provider, settings, sink);
        var error = await Assert.ThrowsAsync<RobloxSharedBudgetDeferredException>(async () =>
            await client.GetAsync("https://example.com/games"));
        Assert.Equal("unexpected_roblox_budget_host", error.ReasonCode);
        Assert.Equal(0, sink.Requests);
    }

    [Fact]
    public void RetryAfterIsBoundedAndAppliedOnlyWhenProviderSignalsThrottle()
    {
        using var throttle = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        throttle.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromDays(3));
        Assert.Equal(TimeSpan.FromDays(1), RobloxSharedBudgetHandler.RetryCooldown(throttle, DateTimeOffset.UtcNow));
        using var ordinary = new HttpResponseMessage(HttpStatusCode.OK);
        Assert.Null(RobloxSharedBudgetHandler.RetryCooldown(ordinary, DateTimeOffset.UtcNow));
    }

    private ServiceProvider Services(IConfiguration config)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<TrendsDbContext>(options => options.UseNpgsql(fixture.ConnectionString));
        services.AddScoped<IJobQueue, PostgresJobQueue>();
        services.AddScoped<IDiscoveryCatalog, PostgresDiscoveryCatalog>();
        services.AddScoped<IDiscoveryWorkQueue, PostgresDiscoveryWorkQueue>();
        return services.BuildServiceProvider();
    }

    private static HttpClient Client(IServiceProvider provider, IConfiguration config, HttpMessageHandler sink) =>
        new(new RobloxSharedBudgetHandler(provider.GetRequiredService<IServiceScopeFactory>(), config,
            TimeProvider.System) { InnerHandler = new ForwardHandler(sink) });

    private static IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Roblox:SharedBudget:RequestsPerMinute"] = "24",
        ["Roblox:SharedBudget:MinimumIntervalMs"] = "60000"
    }).Build();

    // Multiple HttpClients cannot own/dispose the same handler; forwarding wrapper keeps the sink shared.
    private sealed class ForwardHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override void Dispose(bool disposing) { /* sink owned by test */ }
    }

    private sealed class CountingHandler(Func<HttpResponseMessage> response) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            return Task.FromResult(response());
        }
    }

    private sealed class OptionalIconThrottleHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public int IconRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (request.RequestUri!.Host == "thumbnails.roblox.com")
            {
                IconRequests++;
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") };
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
                return Task.FromResult(response);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                "{\"data\":[{\"id\":123,\"rootPlaceId\":11,\"name\":\"Fixture game\",\"creator\":{\"name\":\"Fixture creator\"},\"visits\":1000,\"playing\":7}]}") });
        }
    }
}
