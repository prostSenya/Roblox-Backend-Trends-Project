namespace Roblox.Trends.Application.Jobs;

public sealed class JobExecutionException : Exception
{
	public JobExecutionException(string code, bool retryable = false) : this(code, retryable, null)
	{
	}

	public JobExecutionException(string code, bool retryable, DateTime? retryNotBeforeUtc) : base(code)
	{
		Code = code;
		Retryable = retryable;
		RetryNotBeforeUtc = retryNotBeforeUtc;
	}

	public string Code { get; }
	public bool Retryable { get; }
	public DateTime? RetryNotBeforeUtc { get; }
}
