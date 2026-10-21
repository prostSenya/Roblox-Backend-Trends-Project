using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class GameGrowthReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ReadOnlyApiReturnsPeriodsHistoryRankingsAndValidation()
    {
        DateTime now = DateTime.UtcNow.AddMinutes(-1);
        await SeedAsync(now, 100, start: 200);
        await SeedAsync(now, 200, start: 100);
        await using var factory = new GrowthApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();
        var asOf = Uri.EscapeDataString(now.ToString("O"));
        var report = await client.GetFromJsonAsync<GameGrowthReport>($"/api/v1/roblox/growth/games/100?asOfUtc={asOf}");
        Assert.NotNull(report);
        Assert.Equal("complete", report.Visits.Windows[0].Status);
        // Full history is available, but CCU gains only 4 per day and visits stay at 24 per day.
        Assert.Equal("observed_not_rising", report.QualificationStatus);
        Assert.Equal("growth_not_confirmed", report.QualificationReason);
        Assert.NotNull(report.Qualification);
        Assert.Equal("not_confirmed", report.Qualification.CcuSignal);
        Assert.Equal("not_confirmed", report.Qualification.VisitsSignal);
        Assert.Equal("complete", report.Ccu.Windows[2].Status);
        var history = await client.GetFromJsonAsync<GrowthHistoryPage>($"/api/v1/roblox/growth/games/100/history?metric=ccu&limit=2&asOfUtc={asOf}");
        Assert.Equal(2, history!.Items.Count);
        Assert.NotNull(history.NextBeforeId);
        var second = await client.GetFromJsonAsync<GrowthHistoryPage>(
            $"/api/v1/roblox/growth/games/100/history?metric=ccu&limit=2&asOfUtc={asOf}&beforeObservedAtUtc={Uri.EscapeDataString(history.NextBeforeObservedAtUtc!.Value.ToString("O"))}&beforeId={history.NextBeforeId}");
        Assert.Equal(2, second!.Items.Count);
        Assert.DoesNotContain(second.Items, item => history.Items.Any(first => first.Id == item.Id));
        var ranking = await client.GetFromJsonAsync<GrowthRankingPage>($"/api/v1/roblox/growth/rankings?metric=visits&sortBy=visits_per_day&days=3&asOfUtc={asOf}");
        Assert.Equal("complete", ranking!.Status);
        Assert.Equal(2, ranking.CohortSize);
        Assert.Equal(2, ranking.RankableCount);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/roblox/growth/rankings?days=17")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/roblox/growth/games/100/history?metric=views")).StatusCode);
    }

    [Fact]
    public async Task ExpiredEvidenceIsInvisibleEvenBeforeCleanup()
    {
        DateTime now = DateTime.UtcNow;
        await SeedAsync(now, 100, start: 0);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE game_observations SET persisted_at_utc = statement_timestamp() - INTERVAL '1104 hours', expires_at_utc = statement_timestamp() - INTERVAL '24 hours'");
        }
        await using var factory = new GrowthApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();
        var report = await client.GetFromJsonAsync<GameGrowthReport>("/api/v1/roblox/growth/games/100");
        Assert.Equal("no_observations", report!.Ccu.LatestUnavailableReason);
        var ranking = await client.GetFromJsonAsync<GrowthRankingPage>("/api/v1/roblox/growth/rankings?metric=ccu");
        Assert.Equal(0, ranking!.CohortSize);
    }

    [Fact]
    public async Task NoDatabaseDoesNotInventHistory()
    {
        await using var factory = new GrowthApiFactory(null);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/v1/roblox/growth/games/123")).StatusCode);
    }

    private async Task SeedAsync(DateTime now, long universeId, decimal start)
    {
        await using var db = fixture.CreateContext();
        // Fixture observations must already be persisted at the requested as-of cutoff.
        DateTime persisted = now;
        db.Games.Add(new GameRow
        {
            UniverseId = universeId, Name = $"Game {universeId}", DeveloperName = "fixture",
            FirstSeenAtUtc = persisted, PersistedAtUtc = persisted, ExpiresAtUtc = persisted.AddDays(45)
        });
        for (int n = 0; n <= 56; n++)
        {
            DateTime at = now.AddHours(-14 * 24 + n * 6);
            foreach (string metric in new[] { "ccu", "visits" })
            {
                var id = Guid.NewGuid();
                db.GameObservations.Add(new GameObservationRow
                {
                    Id = id, UniverseId = universeId, SemanticKey = Guid.NewGuid().ToString("N"),
                    PayloadHash = Guid.NewGuid().ToString("N"), SourceId = "roblox", ExternalEntityId = universeId.ToString(),
                    EntityKind = "game", MetricKey = metric, Value = metric == "visits" ? start + n * 6 : 10 + n,
                    UnitScale = metric == "visits" ? "count" : "concurrent_players",
                    WindowStartUtc = at, WindowEndUtc = at, ObservedAtUtc = at, CollectedAtUtc = at,
                    DataQuality = "observed", Provenance = "fixture", AdapterVersion = "test",
                    PersistedAtUtc = persisted, ExpiresAtUtc = persisted.AddDays(45)
                });
            }
        }
        await db.SaveChangesAsync();
    }

    private sealed class GrowthApiFactory(string? connection) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RobloxTrends:LocalDesktop", "true");
            builder.UseSetting("RemoteAccess:AuthEnabled", "false");
            builder.UseSetting("ConnectionStrings:Trends", connection ?? string.Empty);
            builder.UseSetting("ConnectionStrings:Redis", string.Empty);
            builder.ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Trends"] = connection ?? string.Empty,
                    ["ConnectionStrings:Redis"] = string.Empty
                }));
        }
    }
}
