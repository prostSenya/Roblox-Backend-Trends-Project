using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CandidateMonitoringLimitsTests
{
    [Fact]
    public void DefaultsPreserveExistingCapacityAndDirectConstruction()
    {
        var limits = new CandidateMonitoringLimits();
        limits.Validate();
        Assert.Equal(8, limits.MaximumJobsPerTick);
        Assert.Equal(32, limits.MaximumCandidatesPerTick);
        using var db = new TrendsDbContext(new DbContextOptionsBuilder<TrendsDbContext>()
            .UseNpgsql("Host=localhost;Database=unused").Options, TimeProvider.System);
        _ = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), TimeProvider.System,
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
    }

    [Theory]
    [InlineData(0, 32)]
    [InlineData(65, 256)]
    [InlineData(8, 0)]
    [InlineData(8, 257)]
    [InlineData(32, 31)]
    public void InvalidCapacityFailsBeforeDatabaseAccess(int jobs, int scanned)
    {
        Assert.ThrowsAny<ArgumentException>(() => new ServiceCollection().AddTrendsPersistence(
            "Host=localhost;Database=unused", new CandidateMonitoringLimits(jobs, scanned)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(64, 256)]
    public void RegistrationRetainsValidatedCapacityAndBootstrapCounter(int jobs, int scanned)
    {
        var limits = new CandidateMonitoringLimits(jobs, scanned);
        using var provider = new ServiceCollection()
            .AddTrendsPersistence("Host=localhost;Database=unused", limits).BuildServiceProvider();
        Assert.Same(limits, provider.GetRequiredService<CandidateMonitoringLimits>());
        using var scope = provider.CreateScope();
        Assert.IsType<PostgresDiscoveryBootstrapCatalogCounter>(
            scope.ServiceProvider.GetRequiredService<IDiscoveryBootstrapCatalogCounter>());
    }
}
