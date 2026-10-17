namespace Roblox.Trends.Domain.Analytics;

/// <summary>Versioned tolerances for real instant observations; timestamps are never interpolated.</summary>
public static class AnalysisTemporalPolicy
{
	public const int MaximumCurrentAgeMinutes = 15;
	public const int BaselineToleranceMinutes = 15;
	public const int VisitsWindowDays = 7;
	public const int VisitsAccelerationWindowDays = 14;
	public static TimeSpan MaximumCurrentAge => TimeSpan.FromMinutes(MaximumCurrentAgeMinutes);
	public static TimeSpan BaselineTolerance => TimeSpan.FromMinutes(BaselineToleranceMinutes);
	public static TimeSpan VisitsWindow => TimeSpan.FromDays(VisitsWindowDays);

	public static DateTime GetObservationStartUtc(DateTime periodStartUtc, DateTime periodEndUtc)
	{
		DateTime baselineStartUtc = periodEndUtc.AddDays(-VisitsAccelerationWindowDays) - MaximumCurrentAge - BaselineTolerance;
		return baselineStartUtc < periodStartUtc ? baselineStartUtc : periodStartUtc;
	}
}
