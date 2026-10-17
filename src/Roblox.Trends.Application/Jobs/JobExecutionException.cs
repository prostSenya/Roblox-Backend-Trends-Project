namespace Roblox.Trends.Application.Jobs;

public sealed class JobExecutionException(string code, bool retryable = false) : Exception(code)
{
	public string Code { get; } = code;
	public bool Retryable { get; } = retryable;
}
