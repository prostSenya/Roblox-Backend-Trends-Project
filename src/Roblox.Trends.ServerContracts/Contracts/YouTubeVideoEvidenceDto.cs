namespace Roblox.Trends.Contracts;

public sealed record YouTubeVideoEvidenceDto(
	ExternalContentDto Content,
	IReadOnlyList<Guid> LinkIds,
	ObservationDto? CurrentViews,
	ObservationDto? BaselineViews,
	decimal? ElapsedSeconds,
	decimal? ViewsPerDay,
	IReadOnlyList<string> Limitations);
