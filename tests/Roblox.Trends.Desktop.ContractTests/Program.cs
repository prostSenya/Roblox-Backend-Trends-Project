using System.Net;
using System.Net.Http;
using System.Text;
using Roblox.Trends.Application.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Desktop.Networking;

namespace Roblox.Trends.Desktop.ContractTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            await ProbeReady();
            await ProbeNotReadyProblem();
            await ProbeMissingRouteAndUnauthorized();
            await ProbeOffline();
            await ReadJsonSuccessAndNoRetry();
            await ReadExpiredAndUnauthorized();
            await RejectOversizedResponseAndCrossOrigin();
            await CancellationIsNotTimeout();
            await BrowseSerializesFiltersAndReadsBackendDto();
            await BrowseHandlesUnavailableAndInvalidPayload();
            await DetailReadsRealDiscoveryOrigins();
            await GrowthReportUsesServerDto();
            await HistoryUsesServerCursor();
            await HistoryRejectsUnsupportedMetricAndPropagatesErrors();
            Console.WriteLine("PASS: 14 transport/catalog/growth contract scenarios.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static async Task ProbeReady()
    {
        FakeHandler handler = new((request, _) =>
        {
            Equal("/health/ready", request.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        BackendProbeResult result = await Probe(handler).CheckAsync(CancellationToken.None);
        Equal(BackendProbeState.Ready, result.State);
        Equal(200, result.HttpStatus);
        Equal(1, handler.Count);
    }

    private static async Task ProbeNotReadyProblem()
    {
        FakeHandler handler = new((_, _) =>
        {
            HttpResponseMessage response = new(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("{\"title\":\"Database unavailable\"}", Encoding.UTF8, "application/problem+json")
            };
            response.Headers.TryAddWithoutValidation("X-Correlation-ID", "probe-42");
            return Task.FromResult(response);
        });
        BackendProbeResult result = await Probe(handler).CheckAsync(CancellationToken.None);
        Equal(BackendProbeState.NotReady, result.State);
        Check(result.Description.Contains("Database unavailable", StringComparison.Ordinal));
        Equal("probe-42", result.CorrelationId);
    }

    private static async Task ProbeMissingRouteAndUnauthorized()
    {
        foreach ((HttpStatusCode code, BackendProbeState expected) in new[]
                 {
                     (HttpStatusCode.NotFound, BackendProbeState.MissingEndpoint),
                     (HttpStatusCode.Unauthorized, BackendProbeState.AuthenticationRequired)
                 })
        {
            FakeHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(code)));
            Equal(expected, (await Probe(handler).CheckAsync(CancellationToken.None)).State);
        }
    }

    private static async Task ProbeOffline()
    {
        FakeHandler handler = new((_, _) => throw new HttpRequestException("Connection refused"));
        Equal(BackendProbeState.Offline, (await Probe(handler).CheckAsync(CancellationToken.None)).State);
    }

    private static async Task ReadJsonSuccessAndNoRetry()
    {
        FakeHandler handler = new((request, _) =>
        {
            Equal("/api/v1/test?page=1", request.RequestUri?.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"universeId\":123}", Encoding.UTF8, "application/json")
            });
        });
        ApiReadResult<TestGame> result = await Reader(handler).GetAsync<TestGame>("api/v1/test?page=1", CancellationToken.None);
        Equal(ApiReadState.Success, result.State);
        Equal(123UL, result.Value?.UniverseId);
        Equal(1, handler.Count);
    }

    private static async Task ReadExpiredAndUnauthorized()
    {
        foreach ((HttpStatusCode code, ApiReadState expected) in new[]
                 {
                     (HttpStatusCode.Gone, ApiReadState.Expired),
                     (HttpStatusCode.Unauthorized, ApiReadState.Unauthorized),
                     (HttpStatusCode.NoContent, ApiReadState.Empty)
                 })
        {
            FakeHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(code)));
            Equal(expected, (await Reader(handler).GetAsync<TestGame>("api/v1/test", CancellationToken.None)).State);
        }
    }

    private static async Task RejectOversizedResponseAndCrossOrigin()
    {
        FakeHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string('x', 4 * 1024 * 1024 + 1))
        }));
        Equal(ApiReadState.InvalidPayload,
            (await Reader(handler).GetAsync<TestGame>("api/v1/test", CancellationToken.None)).State);
        try
        {
            await Reader(handler).GetAsync<TestGame>("https://example.com/api/v1/test", CancellationToken.None);
            throw new InvalidOperationException("Cross-origin route was accepted.");
        }
        catch (ArgumentException)
        {
            // Expected: a caller cannot override the profile's origin.
        }
    }

    private static async Task CancellationIsNotTimeout()
    {
        FakeHandler handler = new(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(80));
        try
        {
            await Probe(handler).CheckAsync(cancellation.Token);
            throw new InvalidOperationException("Cancellation was swallowed.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Expected: request cancellation should not be reported as timeout/offline.
        }
    }

    private static async Task BrowseSerializesFiltersAndReadsBackendDto()
    {
        FakeHandler handler = new((request, _) =>
        {
            string? route = request.RequestUri?.PathAndQuery;
            Check(route is not null && route.StartsWith("/api/v1/roblox/discovery/candidates/search?", StringComparison.Ordinal));
            Check(route!.Contains("source=all", StringComparison.Ordinal));
            Check(route.Contains("qualification=rising", StringComparison.Ordinal));
            Check(route.Contains("sortBy=ccu_growth", StringComparison.Ordinal));
            Check(route.Contains("minCcu=50", StringComparison.Ordinal));
            Check(route.Contains("page=2", StringComparison.Ordinal));
            Check(route.Contains("pageSize=25", StringComparison.Ordinal));
            Check(route.Contains("search=cat%20%26%20dog", StringComparison.Ordinal));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"filter":{"source":"all","minCcu":50,"qualification":"rising","sortBy":"ccu_growth","page":2,"pageSize":25},
                    "total":27,"coverage":"retained_sources_fresh_monitoring_only",
                    "growthSortSemantics":"ccu_growth=24h_latest-to-nearest-baseline_pct",
                    "items":[{"universeId":123,"name":"A Game","genre":null,"firstSeenAtUtc":"2026-10-19T02:00:00Z",
                    "lastSeenAtUtc":"2026-10-20T02:00:00Z","originCount":2,"latestCcu":null,
                    "ccuObservedAtUtc":null,"ccuGrowthPercent":null,"visitsPerDay":null,
                    "qualification":"rising","monitoringMode":null}]}
                    """, Encoding.UTF8, "application/json")
            });
        });
        DiscoveryCatalogClient client = new(Reader(handler));
        ApiReadResult<DiscoveryBrowsePage> result = await client.BrowseAsync(
            new DiscoveryBrowseFilter("all", 50m, "rising", "ccu_growth", 2, 25, "cat & dog"), CancellationToken.None);
        Equal(ApiReadState.Success, result.State);
        Equal(27L, result.Value?.Total);
        Equal(123L, result.Value?.Items[0].UniverseId);
        Check(result.Value?.Items[0].LatestCcu is null);
        Equal(1, handler.Count);
    }

    private static async Task BrowseHandlesUnavailableAndInvalidPayload()
    {
        FakeHandler missing = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        DiscoveryCatalogClient client = new(Reader(missing));
        Equal(ApiReadState.ServerError,
            (await client.BrowseAsync(new DiscoveryBrowseFilter(), CancellationToken.None)).State);
        FakeHandler malformed = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("broken-json", Encoding.UTF8, "application/json")
        }));
        client = new DiscoveryCatalogClient(Reader(malformed));
        Equal(ApiReadState.InvalidPayload,
            (await client.BrowseAsync(new DiscoveryBrowseFilter(), CancellationToken.None)).State);
    }

    private static async Task DetailReadsRealDiscoveryOrigins()
    {
        FakeHandler handler = new((request, _) =>
        {
            Equal("/api/v1/roblox/discovery/candidates/789/origins?limit=25", request.RequestUri?.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"universeId":789,"items":[],"moreMayExist":false,"note":"retained evidence"}
                    """, Encoding.UTF8, "application/json")
            });
        });
        ApiReadResult<DiscoveryOriginsResponse> result = await new DiscoveryCatalogClient(Reader(handler))
            .GetOriginsAsync(789, CancellationToken.None);
        Equal(ApiReadState.Success, result.State);
        Equal(789L, result.Value?.UniverseId);
        Equal(0, result.Value?.Items.Count);
    }

    private static async Task GrowthReportUsesServerDto()
    {
        FakeHandler handler = new((request, _) =>
        {
            Equal("/api/v1/roblox/growth/games/789", request.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"universeId":789,"policyVersion":"roblox-growth-observation-v1-draft",
                    "asOfUtc":"2026-10-20T06:00:00Z","qualificationStatus":"undetermined",
                    "qualificationReason":"insufficient_comparable_history",
                    "ccu":{"metric":"ccu","unit":"concurrent_players","asOfUtc":"2026-10-20T06:00:00Z",
                    "latestAtUtc":"2026-10-20T05:00:00Z","latestValue":54,
                    "windows":[{"days":1,"status":"insufficient","reason":"baseline_outside_tolerance",
                    "targetStartUtc":"2026-10-19T05:00:00Z","samples":1,"expectedSlots":4,
                    "coveredSlots":1,"coverage":0.25}]},
                    "visits":{"metric":"visits","unit":"count","asOfUtc":"2026-10-20T06:00:00Z",
                    "latestAtUtc":null,"latestValue":null,"windows":[]}}
                    """, Encoding.UTF8, "application/json")
            });
        });
        var response = await new DiscoveryCatalogClient(Reader(handler)).GetGrowthAsync(789, CancellationToken.None);
        Equal(ApiReadState.Success, response.State);
        Equal("insufficient", response.Value?.Ccu.Windows[0].Status);
        Equal(54m, response.Value?.Ccu.LatestValue);
        Check(response.Value?.Visits.LatestValue is null);
    }

    private static async Task HistoryUsesServerCursor()
    {
        FakeHandler handler = new((request, _) =>
        {
            string? path = request.RequestUri?.PathAndQuery;
            Check(path is not null && path.StartsWith("/api/v1/roblox/growth/games/789/history?metric=ccu&limit=100", StringComparison.Ordinal));
            Check(path!.Contains("asOfUtc=", StringComparison.Ordinal));
            Check(path.Contains("beforeObservedAtUtc=", StringComparison.Ordinal));
            Check(path.Contains("beforeId=", StringComparison.Ordinal));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"universeId":789,"metric":"ccu","unit":"concurrent_players",
                    "asOfUtc":"2026-10-20T06:00:00Z","items":[{"id":"7f2d454e-bd51-4d72-88fb-b1b0f857e96e",
                    "observedAtUtc":"2026-10-20T05:00:00Z","value":22,"expiresAtUtc":"2026-10-27T05:00:00Z"}],
                    "nextBeforeObservedAtUtc":null,"nextBeforeId":null,"policyVersion":"roblox-growth-observation-v1-draft"}
                    """, Encoding.UTF8, "application/json")
            });
        });
        var response = await new DiscoveryCatalogClient(Reader(handler)).GetHistoryAsync(789, "ccu",
            new DateTime(2026, 10, 20, 6, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 10, 19, 5, 0, 0, DateTimeKind.Utc),
            Guid.Parse("7f2d454e-bd51-4d72-88fb-b1b0f857e96e"), CancellationToken.None);
        Equal(ApiReadState.Success, response.State);
        Equal(22m, response.Value?.Items[0].Value);
        Equal(1, handler.Count);
    }

    private static async Task HistoryRejectsUnsupportedMetricAndPropagatesErrors()
    {
        FakeHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var client = new DiscoveryCatalogClient(Reader(handler));
        Equal(ApiReadState.ServerError,
            (await client.GetHistoryAsync(789, "visits", null, null, null, CancellationToken.None)).State);
        try
        {
            await client.GetHistoryAsync(789, "views", null, null, null, CancellationToken.None);
            throw new InvalidOperationException("An unsupported metric was accepted.");
        }
        catch (ArgumentException) { }
        Equal(1, handler.Count);
    }

    private static BackendProbe Probe(FakeHandler handler) =>
        new(new FakeFactory(handler), NullLogger<BackendProbe>.Instance);

    private static BackendReadClient Reader(FakeHandler handler) =>
        new(new FakeFactory(handler), NullLogger<BackendReadClient>.Instance);

    private static void Check(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Assertion failed.");
        }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
        }
    }

    private sealed record TestGame(ulong UniverseId);

    private sealed class FakeFactory(FakeHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("http://localhost:5167/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            return response(request, cancellationToken);
        }
    }
}
