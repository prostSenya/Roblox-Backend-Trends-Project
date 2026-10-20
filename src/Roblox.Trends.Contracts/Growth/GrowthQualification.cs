namespace Roblox.Trends.Application.Growth;

public sealed record GrowthQualification(
    string Status, string Reason, string PolicyVersion,
    string CcuSignal, string VisitsSignal,
    decimal? CurrentCcuMean, decimal? PreviousCcuMean,
    decimal? CurrentVisitsPerDay, decimal? PreviousVisitsPerDay);
