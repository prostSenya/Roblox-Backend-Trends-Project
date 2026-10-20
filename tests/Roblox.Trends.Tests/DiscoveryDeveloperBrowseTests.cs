using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class DiscoveryDeveloperBrowseTests
{
    [Fact]
    public async Task DeveloperSourceFilterReachesTheRetainedCatalogReader()
    {
        using DevelopmentApiFactory factory = new();
        using var configured = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IDiscoveryCatalogBrowser, FixtureBrowser>()));
        using HttpClient client = configured.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });

        using HttpResponseMessage response = await client.GetAsync(
            "/api/v1/roblox/discovery/candidates/search?source=roblox_developer&page=1&pageSize=25");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<DiscoveryBrowsePage>();
        Assert.NotNull(page);
        Assert.Equal("roblox_developer", page.Filter.Source);
        Assert.Equal(700, Assert.Single(page.Items).UniverseId);
    }

    private sealed class FixtureBrowser : IDiscoveryCatalogBrowser
    {
        public Task<DiscoveryBrowsePage> BrowseAsync(DiscoveryBrowseFilter filter, CancellationToken cancellationToken) =>
            Task.FromResult(new DiscoveryBrowsePage(filter, 1, "retained_observed_sources_only", "server_policy",
                [new DiscoveryBrowseItem(700, "Developer game", null,
                    new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc),
                    new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc), 1, null, null, null, null, "undetermined", null)]));
    }
}
