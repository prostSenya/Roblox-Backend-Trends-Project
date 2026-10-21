using System.Text.Json.Serialization;

namespace Roblox.Trends.Contracts;

public sealed record GameScoreExplanationDto(
	long UniverseId,
	IReadOnlyDictionary<string, decimal?> NormalizedComponents,
	IReadOnlyDictionary<string, IReadOnlyList<string>> MissingComponents,
	IReadOnlyList<string> Limitations,
	GameTemporalEvidenceDto? TemporalEvidence = null,
	YouTubeIndicatorsDto? YouTubeIndicators = null,
	GoogleTrendsSearchEvidenceDto? SearchIndicators = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GameProductEvidenceDto? ProductEvidence = null);
