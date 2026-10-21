using System.Text.Json.Serialization;

namespace Roblox.Trends.Contracts;

public sealed record GameDetailsDto(
	GameListItemDto Game,
	ClassificationDto[] Classifications,
	ObservationSummaryDto[] ObservationsSummary,
	RelatedVideoDto[] RelatedVideos,
	NoteDto[] Notes,
	string? Description = null, DateTime? DescriptionObservedAtUtc = null, string? DescriptionProvenance = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GameMetadataDto? Metadata = null);
