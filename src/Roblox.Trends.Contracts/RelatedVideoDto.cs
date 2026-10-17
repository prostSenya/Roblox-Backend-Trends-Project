namespace Roblox.Trends.Contracts;

public sealed record RelatedVideoDto(
	string SourceId,
	string ExternalEntityId,
	string Title,
	string Url,
	string Confidence,
	Guid? ClassificationId = null,
	ClassificationEvidenceDto? Evidence = null);
