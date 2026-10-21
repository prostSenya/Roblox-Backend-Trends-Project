namespace Roblox.Trends.Contracts;

public sealed record ProductRankingContextDto(Guid SnapshotId, string AlgorithmVersion, DateTime CreatedAtUtc,
	DateTime PeriodStartUtc, DateTime PeriodEndUtc, int CohortGames, string MembershipScope,
	bool Experimental, string CalibrationStatus, IReadOnlyList<string> Limitations);
