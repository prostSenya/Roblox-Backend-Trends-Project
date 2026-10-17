namespace Roblox.Trends.Infrastructure.Cache;

/// <summary>One instance is shared by request scopes to bound expensive database reads during cache loss.</summary>
public sealed class SnapshotFallbackLimiter : IDisposable
{
	private const int MaximumConcurrency = 8;
	private readonly SemaphoreSlim _semaphore = new(MaximumConcurrency, MaximumConcurrency);

	public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(operation);
		await _semaphore.WaitAsync(cancellationToken);
		try
		{
			return await operation(cancellationToken);
		}
		finally
		{
			_semaphore.Release();
		}
	}

	public void Dispose() => _semaphore.Dispose();
}
