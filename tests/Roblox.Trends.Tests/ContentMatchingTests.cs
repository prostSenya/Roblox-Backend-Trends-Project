using System.Globalization;
using Roblox.Trends.Domain.Classification;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ContentMatchingTests
{
	[Theory]
	[InlineData("New BLOX FRUITS codes!", "Blox Fruits")]
	[InlineData("ＢＬＯＸ　ＦＲＵＩＴＳ update", "Blox Fruits")]
	[InlineData("[Blox-Fruits]: codes", "Blox Fruits")]
	[InlineData("Café World update", "Cafe\u0301 World")]
	[InlineData("МИР КОТОВ новости", "Мир котов")]
	[InlineData("𐐀𐐁 World guide", "𐐨𐐩 World")]
	public void MatchesWholePhrasesWithUnicodeAndPunctuation(string title, string name)
	{
		TitleGameMatch match = Assert.Single(ContentTitleMatcher.MatchGames(title, [new GameTitle(42, name)]));

		Assert.Equal(new TitleGameMatch(42, name, "medium", "game_title_phrase"), match);
	}

	[Theory]
	[InlineData("SuperBlox Fruits")]
	[InlineData("Blox Fruitss")]
	[InlineData("Blox amazing Fruits")]
	[InlineData("Fruit Blox")]
	[InlineData("Blox Fruit")]
	public void RejectsSubstringsReorderedWordsAndFuzzyMatches(string title)
	{
		Assert.Empty(ContentTitleMatcher.MatchGames(title, [new GameTitle(1, "Blox Fruits")]));
	}

	[Fact]
	public void DoesNotRemoveDiacritics()
	{
		Assert.Empty(ContentTitleMatcher.MatchGames("Cafe World", [new GameTitle(1, "Café World")]));
	}

	[Theory]
	[InlineData("Doors", false)]
	[InlineData("Abcdefg", false)]
	[InlineData("Abcdefgh", true)]
	[InlineData("A B", true)]
	[InlineData("A-B", true)]
	[InlineData("！！！", false)]
	public void RequiresDistinctiveGameName(string name, bool expected)
	{
		Assert.Equal(expected ? 1 : 0, ContentTitleMatcher.MatchGames(name, [new GameTitle(1, name)]).Count);
	}

	[Fact]
	public void CountsOnlyAlphanumericCharactersForSingleTokenThreshold()
	{
		// Decomposed combining accents must not make a short generic name eligible.
		Assert.Empty(ContentTitleMatcher.MatchGames("a\u0301\u0302\u0303\u0304\u0305\u0306\u0307\u0308", [new GameTitle(1, "a\u0301\u0302\u0303\u0304\u0305\u0306\u0307\u0308")]));
	}

	[Fact]
	public void IdenticalNormalizedNamesRemainLowConfidenceCandidates()
	{
		IReadOnlyList<TitleGameMatch> matches = ContentTitleMatcher.MatchGames("Blox Fruits", [new GameTitle(9, "BLOX-FRUITS"), new GameTitle(2, "Blox Fruits")]);

		Assert.Equal(new long[] { 2, 9 }, matches.Select(item => item.UniverseId));
		Assert.All(matches, item =>
		{
			Assert.Equal("low", item.Confidence);
			Assert.Equal("ambiguous_game_title", item.RuleId);
		});
	}

	[Fact]
	public void MultipleDistinctGamesRemainSeparateSuggestions()
	{
		IReadOnlyList<TitleGameMatch> matches = ContentTitleMatcher.MatchGames("Blox Fruits vs Pet Simulator", [new GameTitle(7, "Pet Simulator"), new GameTitle(1, "Blox Fruits")]);

		Assert.Equal(new long[] { 1, 7 }, matches.Select(item => item.UniverseId));
		Assert.All(matches, item => Assert.Equal("medium", item.Confidence));
	}

	[Fact]
	public void GameOrderAndDuplicatesDoNotAffectResult()
	{
		GameTitle[] games = [new(5, "BLOX FRUITS"), new(5, "Blox Fruits"), new(8, "Pet Simulator"), new(5, "BLOX FRUITS")];

		TitleGameMatch[] first = ContentTitleMatcher.MatchGames("Blox Fruits Pet Simulator", games).ToArray();
		TitleGameMatch[] second = ContentTitleMatcher.MatchGames("Blox Fruits Pet Simulator", games.Reverse().ToArray()).ToArray();

		Assert.Equal(first, second);
		Assert.Equal(2, first.Length);
		Assert.All(first, item => Assert.Equal("medium", item.Confidence));
	}

	[Fact]
	public void MatchLabelsUsesOnlyExplicitPhrasesAndRetainsOriginalEvidence()
	{
		IReadOnlyList<TitleLabelMatch> matches = ContentTitleMatcher.MatchLabels("PET-TRADING and collecting pets", "mechanic", "trading", ["Pet Trading", "auction"]);

		Assert.Equal(new TitleLabelMatch("mechanic", "trading", "Pet Trading", "low", "label_title_phrase"), Assert.Single(matches));
		Assert.Empty(ContentTitleMatcher.MatchLabels("Trading", "mechanic", "trading", []));
	}

	[Fact]
	public void LabelsAreDeduplicatedAndOrderedIndependentlyOfInput()
	{
		string[] phrases = ["zombies", "Pet Trading", "ＰＥＴ－ＴＲＡＤＩＮＧ", "pet trading", "zombies"];
		TitleLabelMatch[] first = ContentTitleMatcher.MatchLabels("Pet Trading Zombies", "theme", "test", phrases).ToArray();
		TitleLabelMatch[] second = ContentTitleMatcher.MatchLabels("Pet Trading Zombies", "theme", "test", phrases.Reverse().ToArray()).ToArray();

		Assert.Equal(first, second);
		Assert.Equal(new[] { "Pet Trading", "zombies" }, first.Select(item => item.MatchedText));
	}

	[Fact]
	public void ResultsDoNotDependOnCurrentCulture()
	{
		CultureInfo previous = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
			Assert.Single(ContentTitleMatcher.MatchGames("MIGHTY SIMULATOR", [new GameTitle(1, "mighty simulator")]));
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}
	}

	[Fact]
	public void SupportsExactInputLimits()
	{
		string title = new('a', 512);
		GameTitle[] games = Enumerable.Range(1, 100).Select(id => new GameTitle(id, title)).ToArray();
		Assert.Equal(100, ContentTitleMatcher.MatchGames(title, games).Count);
		Assert.Single(ContentTitleMatcher.MatchLabels(new string('a', 64), "theme", new string('v', 80), Enumerable.Repeat(new string('a', 64), 10).ToArray()));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" ")]
	public void RejectsMissingTitleForBothMethods(string? title)
	{
		Assert.ThrowsAny<ArgumentException>(() => ContentTitleMatcher.MatchGames(title!, []));
		Assert.ThrowsAny<ArgumentException>(() => ContentTitleMatcher.MatchLabels(title!, "theme", "space", []));
	}

	[Fact]
	public void RejectsOversizedTitleAndCollections()
	{
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchGames(new string('x', 513), []));
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchLabels(new string('x', 513), "theme", "space", []));
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchGames("title", Enumerable.Range(1, 101).Select(id => new GameTitle(id, "Blox Fruits")).ToArray()));
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", "theme", "space", Enumerable.Repeat("phrase", 11).ToArray()));
		Assert.Throws<ArgumentNullException>(() => ContentTitleMatcher.MatchGames("title", null!));
		Assert.Throws<ArgumentNullException>(() => ContentTitleMatcher.MatchLabels("title", "theme", "space", null!));
	}

	[Theory]
	[InlineData(0, "Blox Fruits")]
	[InlineData(-1, "Blox Fruits")]
	[InlineData(1, null)]
	[InlineData(1, " ")]
	public void RejectsInvalidGame(long id, string? name)
	{
		Assert.ThrowsAny<ArgumentException>(() => ContentTitleMatcher.MatchGames("title", [new GameTitle(id, name!)]));
	}

	[Fact]
	public void RejectsNullAndOversizedGame()
	{
		Assert.Throws<ArgumentNullException>(() => ContentTitleMatcher.MatchGames("title", [null!]));
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchGames("title", [new GameTitle(1, new string('x', 513))]));
	}

	[Theory]
	[InlineData("genre")]
	[InlineData("Mechanic")]
	[InlineData("")]
	[InlineData(null)]
	public void RejectsUnsupportedLabelType(string? labelType)
	{
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", labelType!, "space", []));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" ")]
	[InlineData("!!!")]
	public void RejectsInvalidPhrases(string? phrase)
	{
		Assert.ThrowsAny<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", "theme", "space", [phrase!]));
	}

	[Fact]
	public void RejectsInvalidLabelValueAndOversizedPhrase()
	{
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", "theme", new string('x', 81), []));
		Assert.Throws<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", "theme", "space", [new string('x', 65)]));
		Assert.ThrowsAny<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", "theme", null!, []));
		Assert.ThrowsAny<ArgumentException>(() => ContentTitleMatcher.MatchLabels("title", "theme", " ", []));
	}
}
