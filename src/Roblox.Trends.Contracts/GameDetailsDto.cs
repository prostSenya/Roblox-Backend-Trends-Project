namespace Roblox.Trends.Contracts;

public sealed record GameDetailsDto(
	GameListItemDto Game,
	ClassificationDto[] Classifications,
	ObservationSummaryDto[] ObservationsSummary,
	RelatedVideoDto[] RelatedVideos,
	NoteDto[] Notes);
