using System.Text.Json.Serialization;

namespace Roblox.Trends.Contracts;

public sealed record AnalysisExplanationDto(
	string Normalization,
	IReadOnlyList<string> ComparisonDimensions,
	IReadOnlyList<string> Limitations,
	IReadOnlyList<GameScoreExplanationDto> Games,
	AnalysisTemporalPolicyDto? TemporalPolicy = null,
	IReadOnlyList<ClassificationSuggestionDto>? Classifications = null,
	GoogleTrendsSearchPolicyDto? SearchPolicy = null,
	ExternalInterestPolicyDto? ExternalInterestPolicy = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProductAnalyticsPolicyDto? ProductPolicy = null);
