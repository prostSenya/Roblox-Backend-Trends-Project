using System.Text.Json;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CatalogStatisticsHandlerTests
{
    [Theory]
    [InlineData("shared_rate_limited", true)]
    [InlineData("source_timeout", true)]
    [InlineData("invalid_provider_response", false)]
    public async Task ProviderFailureRetainsRetryDeadlineAndNeverSaves(string code, bool retryable)
    {
        DateTime deadline = DateTime.UtcNow.AddMinutes(2);
        var adapter = new Adapter { Batch = new(SourceAvailability.Unavailable, [], null, code) { RetryNotBeforeUtc = deadline } };
        var store = new Store();
        var error = await Assert.ThrowsAsync<JobExecutionException>(() =>
            new CatalogStatisticsJobHandler([adapter], store, TimeProvider.System).ExecuteAsync(StatisticsLease([1,2]), default));
        Assert.Equal(retryable, error.Retryable);
        Assert.Equal(deadline, error.RetryNotBeforeUtc);
        Assert.False(store.Saved);
        Assert.Equal(1, adapter.CollectCalls);
        Assert.Equal(0, adapter.DiscoverCalls);
    }

    [Fact]
    public async Task InvalidBatchIsRejectedBeforeAnyProviderCall()
    {
        var adapter = new Adapter();
        var handler = new CatalogStatisticsJobHandler([adapter], new Store(), TimeProvider.System);
        await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(StatisticsLease([1,1]), default));
        await Assert.ThrowsAsync<JobExecutionException>(() => handler.ExecuteAsync(StatisticsLease(Enumerable.Range(1,51).Select(i=>(long)i).ToArray()), default));
        Assert.Equal(0, adapter.CollectCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MetadataUsesNoStatisticsAndSkipsFreshDocuments(bool fresh)
    {
        var adapter = new Adapter();
        var store = new Store();
        var handler = new CatalogMetadataJobHandler([adapter], store,
            new Freshness(fresh ? DateTime.UtcNow.AddHours(-1) : null), TimeProvider.System);
        var lease = new JobLease(Guid.NewGuid(), "collection", "{\"universeId\":1}", "roblox", Guid.NewGuid(),
            DateTime.UtcNow.AddMinutes(2), 1, null);
        Assert.True(await handler.ExecuteAsync(lease, default));
        Assert.Equal(0, adapter.CollectCalls);
        Assert.Equal(fresh ? 0 : 1, adapter.DiscoverCalls);
        Assert.Empty(store.Items);
        Assert.Equal(!fresh, store.Metadata is not null);
        Assert.True(store.Saved);
    }

    private static JobLease StatisticsLease(long[] ids) => new(Guid.NewGuid(), CatalogStatisticsJobPayload.JobType,
        JsonSerializer.Serialize(new CatalogStatisticsJobPayload(ids), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        "roblox", Guid.NewGuid(), DateTime.UtcNow.AddMinutes(2), 1, null);

    private sealed class Freshness(DateTime? observed) : IGameMetadataFreshnessReader
    {
        public Task<DateTime?> GetObservedAtAsync(long id, CancellationToken ct) => Task.FromResult(observed);
    }

    private sealed class Store : IObservationStore
    {
        public bool Saved { get; private set; }
        public GameMetadata? Metadata { get; private set; }
        public IReadOnlyList<ObservationDto> Items { get; private set; } = [];
        public Task<IngestionResult> SaveAsync(GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken ct) =>
            throw new InvalidOperationException("Completion must be fenced.");
        public Task<bool> SaveAndCompleteAsync(Guid id, Guid token, GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken ct)
        {
            Saved = true;
            Metadata = game;
            Items = observations;
            return Task.FromResult(true);
        }
    }

    private sealed class Adapter : ITrendSourceAdapter
    {
        public string SourceId => "roblox";
        public int CollectCalls { get; private set; }
        public int DiscoverCalls { get; private set; }
        public SourceBatch<ObservationDto> Batch { get; init; } = new(SourceAvailability.Available, [], null, null);
        public Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken ct)
        {
            CollectCalls++;
            return Task.FromResult(Batch);
        }
        public Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken ct)
        {
            DiscoverCalls++;
            return Task.FromResult(new SourceBatch<SourceEntity>(SourceAvailability.Available,
                [new("1","game","Example",null)],null,null));
        }
    }
}
