using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RobloxDiscoveryCatalogApiTests : IClassFixture<DevelopmentApiFactory>, IDisposable
{
    private readonly HttpClient _client;

    public RobloxDiscoveryCatalogApiTests(DevelopmentApiFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
    }

    [Theory]
    [InlineData("/api/v1/roblox/discovery/candidates")]
    [InlineData("/api/v1/roblox/discovery/candidates/123/origins")]
    [InlineData("/api/v1/roblox/discovery/candidates/counts")]
    [InlineData("/api/v1/roblox/discovery/plans/sample/status")]
    public async Task UnconfiguredBackendDoesNotInventAnEmptyCatalog(string url)
    {
        using var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("not_configured", body.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("/api/v1/roblox/discovery/candidates?limit=101")]
    [InlineData("/api/v1/roblox/discovery/candidates?limit=0")]
    [InlineData("/api/v1/roblox/discovery/candidates?afterUniverseId=-1")]
    [InlineData("/api/v1/roblox/discovery/candidates/-42/origins")]
    [InlineData("/api/v1/roblox/discovery/candidates/counts?fromUtc=2026-10-19T00:00:00Z&untilUtc=2026-10-18T00:00:00Z")]
    public async Task InvalidReadQueryIsRejectedBeforeDatabase(string url)
    {
        using var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public void Dispose() => _client.Dispose();
}
