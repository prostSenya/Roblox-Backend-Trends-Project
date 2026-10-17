namespace Roblox.Trends.Contracts;

public sealed record AnalysisJobRequestDto(
	string PeriodPreset,
	string[] SourceIds,
	string[] Regions,
	string[] Languages,
	AnalysisFilterDto Filters,
	string Priority,
	Guid? GoogleTrendsImportId = null);
