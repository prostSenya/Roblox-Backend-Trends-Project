namespace Roblox.Trends.Application.Growth;

/// <summary>Server-owned chart data. Raw retained timestamps/values are never interpolated.</summary>
public interface IGameGrowthCardReader
{
    Task<GameGrowthCard?> ReadAsync(long universeId, DateTime asOfUtc, int historyLimit,
        CancellationToken cancellationToken);
}
