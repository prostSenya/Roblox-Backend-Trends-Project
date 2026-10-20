namespace Roblox.Trends.Contracts;

public sealed record AnalysisSnapshotDto(
	Guid SnapshotId,
	string AlgorithmVersion,
	DateTime CreatedAtUtc,
	DateTime PeriodStartUtc,
	DateTime PeriodEndUtc,
	IReadOnlyList<GameListItemDto> Games,
	AnalysisExplanationDto? Explanation = null);
