using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Analysis;

public sealed record AnalysisInput(
	AnalysisJobRequestDto Request,
	DateTime CapturedAtUtc,
	DateTime PeriodStartUtc,
	DateTime PeriodEndUtc,
	DateTime EarliestExpiryUtc,
	IReadOnlyList<GameListItemDto> Games,
	IReadOnlyList<ObservationDto> Observations,
	IReadOnlyList<ClassificationSuggestionDto>? Classifications = null,
	IReadOnlyList<ExternalContentDto>? ExternalContent = null,
	IReadOnlyList<ObservationDto>? ExternalObservations = null,
	GoogleTrendsImportDto? GoogleTrendsImport = null,
	IReadOnlyDictionary<long, DateTime>? GamePersistedAtUtc = null,
	IReadOnlyDictionary<long, DateTime>? GameCreatedAtUtc = null);
