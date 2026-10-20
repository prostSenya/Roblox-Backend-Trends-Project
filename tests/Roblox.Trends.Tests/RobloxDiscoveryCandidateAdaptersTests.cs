using System.Text.Json;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Tests;

/// <summary>Offline synthetic contract candidates: these tests are NOT evidence of live API compatibility.</summary>
public sealed class RobloxDiscoveryCandidateAdaptersTests
{
    private readonly RobloxDiscoveryPageAdapter _parser = new();

    [Fact]
    public void SearchIgnoresUserVerticalPreservesUniverseIdentityAndContinues()
    {
        var work = Search();
        var page = _parser.Parse(work, """
            {"searchResults":[
              {"contentGroupType":"User","contents":[{"id":9,"name":"Account"}]},
              {"contentGroupType":"Game","contents":[
                {"universeId":345,"placeId":999,"name":"Game A"},
                {"universeId":346,"name":"Game B"}]}
            ],"nextPageToken":"next!page"}
            """, DateTime.UtcNow);
        Assert.Equal("complete", page.Coverage);
        Assert.Equal(new long[] { 345, 346 }, page.Origins.Select(item => item.UniverseId).ToArray());
        Assert.All(page.Origins, item => Assert.Equal("roblox_search", item.SourceId));
        Assert.DoesNotContain(page.Origins, item => item.UniverseId == 999);
        Assert.Equal(999, JsonDocument.Parse(page.Origins[0].EvidenceJson)
            .RootElement.GetProperty("ProviderPlaceId").GetInt64());
        var next = Assert.Single(page.Continuations);
        Assert.Equal("next!page", JsonSerializer.Deserialize<SearchDiscoveryPayload>(next.RequestJson)!.PageToken);
        Assert.Equal(1, next.Depth);
        Assert.Contains("pageToken=next%21page", _parser.BuildRequestUri(next).Query);
    }

    [Fact]
    public void SearchUnknownSchemaDoesNotBecomeFalseEmptySuccess()
    {
        var work = Search();
        Assert.Throws<DiscoverySourceContractException>(() =>
            _parser.Parse(work, "{\"items\":[]}", DateTime.UtcNow));
        Assert.Throws<DiscoverySourceContractException>(() =>
            _parser.Parse(work, "{\"searchResults\":[{\"contentGroupType\":\"Game\",\"contents\":[{\"placeId\":7}]}]}", DateTime.UtcNow));
    }

    [Fact]
    public void SearchCycleAndMaximumPagesAreMarkedPartial()
    {
        var first = Search();
        var payload = JsonSerializer.Deserialize<SearchDiscoveryPayload>(first.RequestJson)!;
        var cycle = DiscoverySourcePlanner.SearchWork(first.Plan, payload with { PageToken = "loop", PageIndex = 1 }, first.PathJson);
        var partial = _parser.Parse(cycle, "{\"searchResults\":[],\"nextPageToken\":\"loop\"}", DateTime.UtcNow);
        Assert.Equal("partial", partial.Coverage);
        Assert.Equal("repeated_search_cursor", partial.ReasonCode);
        Assert.Empty(partial.Continuations);
        var max = DiscoverySourcePlanner.SearchWork(first.Plan,
            payload with { PageToken = "different", PageIndex = 2, MaximumPages = 3 }, first.PathJson);
        partial = _parser.Parse(max, "{\"searchResults\":[],\"nextPageToken\":\"new\"}", DateTime.UtcNow);
        Assert.Equal("search_page_depth_bound", partial.ReasonCode);
    }

    [Fact]
    public void RecommendationGraphHonorsCyclesAndKeepsIndependentIds()
    {
        var work = Recommendation();
        var page = _parser.Parse(work, """
            {"games":[
              {"universeId":100,"name":"Self"},
              {"universeId":200,"placeId":8888,"name":"Other"},
              {"universeId":300,"name":"Other B"}],"nextPaginationKey":"next"}
            """, DateTime.UtcNow);
        Assert.Equal(new long[] { 200, 300 }, page.Origins.Select(item => item.UniverseId).ToArray());
        Assert.Equal(3, page.Continuations.Count); // two graph children + next page
        Assert.Equal(1, page.Continuations.Count(x => x.WorkKey != work.WorkKey && x.Depth == 0));
        Assert.Equal(2, page.Continuations.Count(x => x.Depth == 1));
        var child = page.Continuations.Single(x =>
            JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(x.RequestJson)!.UniverseId == 200);
        var path = JsonSerializer.Deserialize<RecommendationDiscoveryPath>(child.PathJson)!;
        Assert.Equal(new long[] { 100, 200 }, path.Trail);
        Assert.Equal(100, child.SeedUniverseId);
        Assert.Equal(200, JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(child.RequestJson)!.UniverseId);
        Assert.Contains("/100", _parser.BuildRequestUri(work).AbsolutePath);
    }

    [Fact]
    public void RecommendationUsesSameWorkForTwoSeedsAndDoesNotTraverseAncestor()
    {
        var plan = Recommendation().Plan;
        var payload = new RecommendationDiscoveryPayload(200, null, 0, 2, 2);
        var first = DiscoverySourcePlanner.RecommendationWork(plan, payload,
            new RecommendationDiscoveryPath(100, [100, 200]), 1);
        var second = DiscoverySourcePlanner.RecommendationWork(plan, payload,
            new RecommendationDiscoveryPath(300, [300, 200]), 1);
        Assert.Equal(first.WorkKey, second.WorkKey);
        Assert.Equal(first.RequestJson, second.RequestJson);
        Assert.NotEqual(first.PathJson, second.PathJson);
        var page = _parser.Parse(first,
            "{\"games\":[{\"universeId\":100},{\"universeId\":400}],\"nextPaginationKey\":null}", DateTime.UtcNow);
        Assert.Single(page.Continuations);
        Assert.Equal(400, JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(page.Continuations[0].RequestJson)!.UniverseId);
    }

    [Fact]
    public void RecommendationRejectsPlaceOnlyPayloadAndCycleCursor()
    {
        var work = Recommendation();
        Assert.Throws<DiscoverySourceContractException>(() =>
            _parser.Parse(work, "{\"games\":[{\"placeId\":5}]}", DateTime.UtcNow));
        var payload = JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(work.RequestJson)!;
        var repeated = DiscoverySourcePlanner.RecommendationWork(work.Plan,
            payload with { PaginationKey = "loop", PageIndex = 1 },
            new RecommendationDiscoveryPath(100, [100]), 0);
        var page = _parser.Parse(repeated,
            "{\"games\":[],\"nextPaginationKey\":\"loop\"}", DateTime.UtcNow);
        Assert.Equal("partial", page.Coverage);
        Assert.Equal("repeated_recommendation_cursor", page.ReasonCode);
    }

    [Fact]
    public void SearchLiveShapePreservesRootPlaceIdAndMakesProgressAcrossPages()
    {
        // Representative structure and IDs from the 2026-10-20 manual Search probe.
        // This is not the raw provider JSON or a stability guarantee.
        var first = Search();
        var page1 = _parser.Parse(first, """
            {"searchResults":[{"contentGroupType":"Game","contents":[
              {"universeId":5688684783,"rootPlaceId":10045,"name":"A"},
              {"universeId":6343637170,"rootPlaceId":20056,"name":"B"}
            ]}],"nextPageToken":"page-2"}
            """, DateTime.UtcNow);
        Assert.Equal(2, page1.Origins.Count);
        Assert.Equal(10045, JsonDocument.Parse(page1.Origins[0].EvidenceJson)
            .RootElement.GetProperty("ProviderPlaceId").GetInt64());
        var second = Assert.Single(page1.Continuations);
        var payload = JsonSerializer.Deserialize<SearchDiscoveryPayload>(second.RequestJson)!;
        Assert.Equal(64, payload.PreviousPageFingerprint!.Length);
        var page2 = _parser.Parse(second, """
            {"searchResults":[{"contentGroupType":"Game","contents":[
              {"universeId":10761115872,"rootPlaceId":30067,"name":"C"},
              {"universeId":10373715915,"rootPlaceId":40078,"name":"D"}
            ]}],"nextPageToken":"page-3"}
            """, DateTime.UtcNow);
        Assert.Equal(new long[] { 10761115872, 10373715915 },
            page2.Origins.Select(o => o.UniverseId).ToArray());
        Assert.Single(page2.Continuations);
    }

    [Fact]
    public void SearchStopsWhenCursorAdvancesButGamesRepeatInDifferentOrder()
    {
        var first = Search();
        var page1 = _parser.Parse(first, """
            {"searchResults":[{"contentGroupType":"Game","contents":[
              {"universeId":10},{"universeId":20},{"universeId":20}
            ]}],"nextPageToken":"cursor-2"}
            """, DateTime.UtcNow);
        Assert.Equal(2, page1.Origins.Count); // same-page duplicates are ignored
        var second = Assert.Single(page1.Continuations);
        var page2 = _parser.Parse(second, """
            {"searchResults":[{"contentGroupType":"Game","contents":[
              {"universeId":20},{"universeId":10}
            ]}],"nextPageToken":"cursor-3"}
            """, DateTime.UtcNow);
        Assert.Equal("partial", page2.Coverage);
        Assert.Equal("repeated_search_page", page2.ReasonCode);
        Assert.Empty(page2.Origins);
        Assert.Empty(page2.Continuations);
    }

    [Fact]
    public void RecommendationsStopsWhenCursorChangesButAllSixGamesRepeat()
    {
        // Observed 2026-10-20: six IDs on both pages, different continuation cursors.
        var first = Recommendation();
        var page1 = _parser.Parse(first, """
            {"games":[
              {"universeId":1686885941,"placeId":1001},
              {"universeId":648454481,"placeId":1002},
              {"universeId":1451439645},
              {"universeId":10563114921},
              {"universeId":383310974},
              {"universeId":3508322461}
            ],"nextPaginationKey":"rec-page-2"}
            """, DateTime.UtcNow);
        Assert.Equal(6, page1.Origins.Count);
        var second = Assert.Single(page1.Continuations.Where(x => x.Depth == 0));
        Assert.NotNull(JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(second.RequestJson)!
            .PreviousPageFingerprint);
        var page2 = _parser.Parse(second, """
            {"games":[
              {"universeId":3508322461},
              {"universeId":383310974},
              {"universeId":10563114921},
              {"universeId":1451439645},
              {"universeId":648454481},
              {"universeId":1686885941}
            ],"nextPaginationKey":"rec-page-3"}
            """, DateTime.UtcNow);
        Assert.Equal("partial", page2.Coverage);
        Assert.Equal("repeated_recommendation_page", page2.ReasonCode);
        Assert.Empty(page2.Origins);
        Assert.Empty(page2.Continuations); // no new graph edges or further page
    }

    [Fact]
    public void RecommendationSecondPageWithNewGamesStillProducesOrigins()
    {
        // Allows an already staged bounded page to finish if it actually adds novel IDs.
        var first = Recommendation();
        var page1 = _parser.Parse(first,
            "{\"games\":[{\"universeId\":200}],\"nextPaginationKey\":\"next\"}", DateTime.UtcNow);
        var next = Assert.Single(page1.Continuations.Where(x => x.Depth == 0));
        var page2 = _parser.Parse(next,
            "{\"games\":[{\"universeId\":300}],\"nextPaginationKey\":null}", DateTime.UtcNow);
        Assert.Equal("complete", page2.Coverage);
        Assert.Equal(300, Assert.Single(page2.Origins).UniverseId);
        Assert.DoesNotContain(page2.Continuations, item => item.Depth == 0);
    }

    [Fact]
    public void DiscoveryRejectsMalformedFingerprintInQueuedContinuation()
    {
        var work = Search();
        var request = JsonSerializer.Deserialize<SearchDiscoveryPayload>(work.RequestJson)!;
        Assert.Throws<ArgumentException>(() => DiscoverySourcePlanner.SearchWork(work.Plan,
            request with { PageIndex = 1, PageToken = "next", PreviousPageFingerprint = "not-a-sha256" }, "{}"));
        var recommendation = Recommendation();
        var graph = JsonSerializer.Deserialize<RecommendationDiscoveryPayload>(recommendation.RequestJson)!;
        Assert.Throws<ArgumentException>(() => DiscoverySourcePlanner.RecommendationWork(
            recommendation.Plan, graph with { PreviousPageFingerprint = "nonsense" },
            new RecommendationDiscoveryPath(100, [100]), 0));
    }

    private static DiscoveryWorkRequest Search()
    {
        var plan = new DiscoveryWorkPlan("search-test", "roblox_search", "v1",
            DateTime.UtcNow.AddDays(1), 100);
        return DiscoverySourcePlanner.SearchWork(plan,
            new SearchDiscoveryPayload("obby", new string('a', 64), "test-v1",
                Guid.Empty.ToString("D"), null, 0, 3), "{}");
    }

    private static DiscoveryWorkRequest Recommendation()
    {
        var plan = new DiscoveryWorkPlan("recommendations-test", "roblox_recommendations", "v1",
            DateTime.UtcNow.AddDays(1), 100);
        return DiscoverySourcePlanner.RecommendationWork(plan,
            new RecommendationDiscoveryPayload(100, null, 0, 2, 2),
            new RecommendationDiscoveryPath(100, [100]), 0);
    }
}
