namespace Roblox.Trends.Contracts;

/// <summary>Reviewer is an attributed local research name, not an authenticated identity.</summary>
public sealed record ClassificationReviewRequestDto(string Decision, string ExpectedStatus, string Reviewer, string? Note = null);
