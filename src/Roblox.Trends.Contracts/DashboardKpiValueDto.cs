namespace Roblox.Trends.Contracts;

public sealed record DashboardKpiValueDto(string Key, long? Value, string Unit, string Scope,
	string PolicyVersion, DateTime AsOfUtc, IReadOnlyList<string> Reasons, long? Denominator = null,
	long? UnknownOrStale = null, DateTime? WindowStartUtc = null, DateTime? WindowEndUtc = null);
