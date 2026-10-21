using System.Globalization;
using System.Text;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Classification;

public static class ClassificationRequestValidator
{
	public const int MaximumTargets = 100;
	public const int MaximumRules = 20;
	public const int MaximumSuggestions = 500;

	public static bool IsValid(ClassificationGenerateRequestDto? request) => request is not null
		&& request.UniverseIds is { Length: > 0 and <= MaximumTargets } && request.UniverseIds.All(id => id > 0)
		&& request.ExternalEntityIds is { Length: <= MaximumTargets } && request.ExternalEntityIds.All(id => id != Guid.Empty)
		&& request.LabelRules is { Length: <= MaximumRules } && request.LabelRules.All(rule => rule is not null
			&& rule.LabelType is "mechanic" or "theme" && IsText(rule.LabelValue, 80)
			&& rule.Phrases is { Length: > 0 and <= 10 } && rule.Phrases.All(phrase => IsText(phrase, 64) && HasWords(phrase)));

	public static bool IsValid(ClassificationProposalRequestDto? request) => request is not null
		&& IsTarget(request.TargetKind, request.TargetId) && IsText(request.Reason, 1000)
		&& (request.LabelType is "mechanic" or "theme" && IsText(request.LabelValue, 80)
			|| request.TargetKind == "external_entity" && request.LabelType == "game_link" && IsUniverseId(request.LabelValue)
			|| request.TargetKind == "game" && request.LabelType == "social_format"
				&& request.LabelValue is "solo" or "cooperative" or "competitive" or "social_roleplay" or "mixed"
			|| request.LabelType == "origin_group" && IsGroupId(request.LabelValue)
			|| request.TargetKind == "game" && request.LabelType == "owner_group" && IsGroupId(request.LabelValue)
			|| request.TargetKind == "game" && request.LabelType == "anomaly_review" && request.LabelValue == "confirmed_change")
		&& (request.LabelType == "anomaly_review"
			? request.EvidenceField == "visits_velocity_change"
				&& request.EvidenceWindowStartUtc is { Kind: DateTimeKind.Utc } start
				&& request.EvidenceObservedAtUtc is { Kind: DateTimeKind.Utc } end && start < end
			: request.EvidenceField is null && request.EvidenceObservedAtUtc is null && request.EvidenceWindowStartUtc is null);

	public static bool IsValid(ClassificationReviewRequestDto? request) => request is not null
		&& request.Decision is "accept" or "reject" && request.ExpectedStatus is "suggested" or "accepted" or "rejected"
		&& IsText(request.Reviewer, 100) && (request.Note is null || IsText(request.Note, 1000));

	public static bool IsValid(ClassificationSuggestionQuery? query) => query is not null && query.Pagination is not null
		&& query.Pagination.IsValid && (query.Status is null or "suggested" or "accepted" or "rejected")
		&& (query.TargetKind is null or "game" or "external_entity")
		&& (query.TargetId is null || query.TargetKind is not null && IsTarget(query.TargetKind, query.TargetId));

	public static bool IsSource(string? sourceId) => sourceId is null or "youtube" or "tiktok" or "google_trends" or "wordstat";

	private static bool IsGroupId(string? value) => value is { Length: > 0 and <= 80 }
		&& value[0] is >= 'a' and <= 'z' or >= '0' and <= '9'
		&& value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');

	private static bool IsTarget(string? kind, string? id) => kind == "game" && IsUniverseId(id)
		|| kind == "external_entity" && Guid.TryParseExact(id, "D", out Guid value) && value != Guid.Empty && value.ToString("D") == id;

	private static bool IsUniverseId(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long id)
		&& id > 0 && id.ToString(CultureInfo.InvariantCulture) == value;

	private static bool IsText(string? value, int maximumLength) => string.IsNullOrWhiteSpace(value) == false
		&& value.Length <= maximumLength && value.Any(char.IsControl) == false;

	private static bool HasWords(string value)
	{
		try
		{
			return value.Normalize(NormalizationForm.FormKC).EnumerateRunes().Any(Rune.IsLetterOrDigit);
		}
		catch (ArgumentException)
		{
			return false;
		}
	}
}
