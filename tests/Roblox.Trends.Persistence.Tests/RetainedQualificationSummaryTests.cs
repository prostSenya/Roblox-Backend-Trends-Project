using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class RetainedQualificationSummaryTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task NewAndGenreOnlyCandidatesAreUnknownNotZeroGrowth()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await new PostgresDiscoveryCatalog(db).IngestAsync([
            Origin(1001, "roblox_charts", "{\"Kind\":\"genre\"}", now),
            Origin(1001, "roblox_search", "{}", now),
            Origin(1002, "roblox_recommendations", "{}", now)
        ], null, default);
        var service = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), TimeProvider.System,
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
        var count = await service.GetRetainedQualificationAsync(default);
        Assert.Equal(2, count.RetainedCandidates);
        Assert.Equal(1, count.GenreDiscoveryCandidates);
        Assert.Equal(0, count.FreshQualifiedRising);
        Assert.Equal(0, count.FreshEvaluatedNotRising);
        Assert.Equal(2, count.UnknownOrStale);
        Assert.Equal("partial_unknown", count.Coverage);
    }

    private static DiscoveryOrigin Origin(long id, string source, string evidence, DateTime now)
    {
        string key = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{source}:{id}"))).ToLowerInvariant();
        return new(id, source, key, now.AddMinutes(-1), evidence);
    }
}
