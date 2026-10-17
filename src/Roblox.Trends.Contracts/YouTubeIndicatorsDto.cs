namespace Roblox.Trends.Contracts;

public sealed record YouTubeIndicatorsDto(
	string Scope,
	DateTime WindowStartUtc,
	DateTime WindowEndUtc,
	DateTime PreviousWindowStartUtc,
	int LinkedVideoCount,
	int CompleteViewPairCount,
	decimal? ActivityViewsPerDay,
	int? NewContentCount7d,
	int? DistinctChannels7d,
	int? PreviousDistinctChannels7d,
	int? CreatorBreadthGrowth7d,
	IReadOnlyList<YouTubeVideoEvidenceDto> Videos,
	IReadOnlyList<string> Limitations);
