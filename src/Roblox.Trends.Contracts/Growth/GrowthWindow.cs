namespace Roblox.Trends.Application.Growth;

public sealed record GrowthWindow(
    int Days, string Status, string? Reason,
    DateTime TargetStartUtc, DateTime? ActualStartUtc, DateTime? ActualEndUtc,
    double? ActualDurationHours, int Samples, int ExpectedSlots, int CoveredSlots,
    decimal Coverage, decimal? SampledMean,
    GrowthChange? Change, decimal? VisitsPerDay,
    decimal? PreviousVisitsPerDay, decimal? VisitsRateChangePercent,
    string? VisitsRateChangeUnavailableReason);
