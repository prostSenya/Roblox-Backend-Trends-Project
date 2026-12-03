namespace Roblox.Trends.Application.Jobs;

public sealed record CatalogStatisticsJobPayload(long[] UniverseIds)
{
    public const string JobType = "catalog_statistics";
    public const int MaximumBatchSize = 50;
}
