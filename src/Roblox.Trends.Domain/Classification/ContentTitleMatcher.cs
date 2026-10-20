using System.Globalization;
using System.Text;

namespace Roblox.Trends.Domain.Classification;

/// <summary>Produces title evidence for review; matches never imply an accepted classification.</summary>
public static class ContentTitleMatcher
{
	public const string RuleVersion = "title-phrases-v1";
	public const string DescriptionRuleVersion = "description-phrases-v1";
	private const int MaximumDescriptionLength = 4096;
	private const int MaximumTitleLength = 512;
	private const int MaximumGames = 100;
	private const int MaximumPhrases = 10;
	private const int MaximumPhraseLength = 64;
	private const int MaximumLabelLength = 80;
	private const int MinimumSingleTokenLetters = 8;

	public static IReadOnlyList<TitleGameMatch> MatchGames(string title, IReadOnlyList<GameTitle> games)
	{
		ValidateText(title, MaximumTitleLength, nameof(title));
		ArgumentNullException.ThrowIfNull(games);
		if (games.Count > MaximumGames)
		{
			throw new ArgumentException($"At most {MaximumGames} games are supported.", nameof(games));
		}

		var normalizedGames = new List<(GameTitle Game, string Phrase)>();
		foreach (GameTitle game in games)
		{
			ArgumentNullException.ThrowIfNull(game);
			if (game.UniverseId <= 0)
			{
				throw new ArgumentException("Game Universe IDs must be positive.", nameof(games));
			}
			ValidateText(game.Name, MaximumTitleLength, nameof(games));
			string phrase = Normalize(game.Name);
			if (phrase.Length > 0 && (phrase.Contains(' ') || CountLettersAndDigits(phrase) >= MinimumSingleTokenLetters))
			{
				normalizedGames.Add((game, phrase));
			}
		}

		string normalizedTitle = $" {Normalize(title)} ";
		var matches = new List<TitleGameMatch>();
		foreach (var group in normalizedGames.GroupBy(item => item.Phrase, StringComparer.Ordinal))
		{
			if (normalizedTitle.Contains($" {group.Key} ", StringComparison.Ordinal) == false)
			{
				continue;
			}
			bool ambiguous = group.Select(item => item.Game.UniverseId).Distinct().Skip(1).Any();
			foreach (var candidate in group)
			{
				matches.Add(new TitleGameMatch(candidate.Game.UniverseId, candidate.Game.Name,
					ambiguous ? "low" : "medium", ambiguous ? "ambiguous_game_title" : "game_title_phrase"));
			}
		}

		// Prefer the ambiguous evidence if conflicting aliases were supplied for the same game.
		return matches.OrderBy(item => item.UniverseId)
			.ThenBy(item => item.Confidence == "low" ? 0 : 1)
			.ThenBy(item => item.MatchedText, StringComparer.Ordinal)
			.DistinctBy(item => item.UniverseId).ToArray();
	}

	public static IReadOnlyList<TitleLabelMatch> MatchLabels(string title, string labelType, string labelValue, IReadOnlyList<string> phrases) =>
		MatchLabelPhrases(title, labelType, labelValue, phrases, MaximumTitleLength, "label_title_phrase");

	public static IReadOnlyList<TitleLabelMatch> MatchDescriptionLabels(string description, string labelType,
		string labelValue, IReadOnlyList<string> phrases) =>
		MatchLabelPhrases(description, labelType, labelValue, phrases, MaximumDescriptionLength, "label_description_phrase");

	private static IReadOnlyList<TitleLabelMatch> MatchLabelPhrases(string title, string labelType, string labelValue,
		IReadOnlyList<string> phrases, int maximumLength, string ruleId)
	{
		ValidateText(title, maximumLength, nameof(title));
		if (labelType is not ("mechanic" or "theme"))
		{
			throw new ArgumentException("Label type must be mechanic or theme.", nameof(labelType));
		}
		ValidateText(labelValue, MaximumLabelLength, nameof(labelValue));
		ArgumentNullException.ThrowIfNull(phrases);
		if (phrases.Count > MaximumPhrases)
		{
			throw new ArgumentException($"At most {MaximumPhrases} phrases are supported.", nameof(phrases));
		}

		var normalizedPhrases = new List<(string Original, string Normalized)>();
		foreach (string phrase in phrases)
		{
			ValidateText(phrase, MaximumPhraseLength, nameof(phrases));
			string normalized = Normalize(phrase);
			if (normalized.Length == 0)
			{
				throw new ArgumentException("Phrases must contain letters or digits.", nameof(phrases));
			}
			normalizedPhrases.Add((phrase, normalized));
		}

		string normalizedTitle = $" {Normalize(title)} ";
		return normalizedPhrases.OrderBy(item => item.Normalized, StringComparer.Ordinal)
			.ThenBy(item => item.Original, StringComparer.Ordinal)
			.DistinctBy(item => item.Normalized)
			.Where(item => normalizedTitle.Contains($" {item.Normalized} ", StringComparison.Ordinal))
			.Select(item => new TitleLabelMatch(labelType, labelValue, item.Original, "low", ruleId))
			.ToArray();
	}

	private static void ValidateText(string value, int maximumLength, string parameterName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
		if (value.Length > maximumLength)
		{
			throw new ArgumentException($"Text must not exceed {maximumLength} characters.", parameterName);
		}
	}

	private static string Normalize(string value)
	{
		var normalized = new StringBuilder();
		bool insideToken = false;
		foreach (Rune rune in value.Normalize(NormalizationForm.FormKC).ToUpperInvariant().EnumerateRunes())
		{
			UnicodeCategory category = Rune.GetUnicodeCategory(rune);
			bool combiningMark = category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
			if (Rune.IsLetterOrDigit(rune) || (combiningMark && insideToken))
			{
				normalized.Append(rune.ToString());
				insideToken = true;
			}
			else if (insideToken)
			{
				normalized.Append(' ');
				insideToken = false;
			}
		}
		return normalized.ToString().TrimEnd();
	}

	private static int CountLettersAndDigits(string value)
	{
		int count = 0;
		foreach (Rune rune in value.EnumerateRunes())
		{
			if (Rune.IsLetterOrDigit(rune))
			{
				count++;
			}
		}
		return count;
	}
}
