namespace Roblox.Trends.Domain.Analytics;

public sealed record ScoreResult(decimal? Value, IReadOnlyList<string> MissingComponents);
