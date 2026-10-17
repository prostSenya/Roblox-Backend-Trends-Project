namespace Roblox.Trends.Application.Persistence;

public sealed record IngestionResult(int Inserted, int Duplicates, IReadOnlyList<string> ConflictKeys);
