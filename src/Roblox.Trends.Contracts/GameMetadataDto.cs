namespace Roblox.Trends.Contracts;

/// <summary>Public provider metadata; creator identity does not establish independent ownership.</summary>
public sealed record GameMetadataDto(long? RootPlaceId, DateTime? CreatedAtUtc, DateTime? UpdatedAtUtc,
	string? GameUrl, long? CreatorId, string? CreatorType, DateTime? ObservedAtUtc, string? Provenance,
	string? Quality, string? IconUrl, DateTime? IconObservedAtUtc, string? IconProvenance);
