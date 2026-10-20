namespace Roblox.Trends.Adapters.Roblox;

/// <summary>Indicates no outbound Roblox HTTP request was made (or coordination failed).</summary>
public sealed class RobloxSharedBudgetDeferredException : Exception
{
    public string ReasonCode { get; }
    public DateTime? RetryAtUtc { get; }

    public RobloxSharedBudgetDeferredException(string reason, DateTime? retryAtUtc = null) : base(reason)
    { ReasonCode = reason; RetryAtUtc = retryAtUtc; }
    public RobloxSharedBudgetDeferredException(string reason, Exception inner) : base(reason, inner)
    { ReasonCode = reason; }
}
