using System.Text.Json;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class YouTubeIndicatorTests
{
	private static readonly DateTime s_anchor = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);
	private static readonly Guid s_contentId = Guid.Parse("10000000-0000-0000-0000-000000000001");

	[Fact]
	public void ActivityUsesActualElapsedTimeAndPreservesRawEvidence()
	{
		DateTime current = s_anchor.AddMinutes(-3);
		DateTime baseline = current.AddDays(-7).AddMinutes(-10);
		YouTubeIndicatorsDto result = Build(Input(observations: [Views(800m, current), Views(100m, baseline)]));

		Assert.Equal(700m / ((current - baseline).Ticks / (decimal)TimeSpan.TicksPerDay), result.ActivityViewsPerDay);
		Assert.Equal(1, result.CompleteViewPairCount);
		YouTubeVideoEvidenceDto evidence = Assert.Single(result.Videos);
		Assert.Equal(current, evidence.CurrentViews!.ObservedAtUtc);
		Assert.Equal(baseline, evidence.BaselineViews!.ObservedAtUtc);
		Assert.Equal((current - baseline).TotalSeconds, (double)evidence.ElapsedSeconds!.Value);
		Assert.Equal("tracked_accepted_linked_youtube_videos", result.Scope);
	}

	[Fact]
	public void KnownOldCorpusCanProduceRealZerosWithoutRequiringChannels()
	{
		YouTubeIndicatorsDto result = Build(Input(content: [Content(published: s_anchor.AddDays(-20), channel: null)],
			observations: [Views(100m, s_anchor), Views(100m, s_anchor.AddDays(-7))]));

		Assert.Equal(0m, result.ActivityViewsPerDay);
		Assert.Equal(0, result.NewContentCount7d);
		Assert.Equal(0, result.DistinctChannels7d);
		Assert.Equal(0, result.PreviousDistinctChannels7d);
		Assert.Equal(0, result.CreatorBreadthGrowth7d);
	}

	[Fact]
	public void MissingLinkedCorpusIsUnknownRatherThanZero()
	{
		YouTubeIndicatorsDto result = Build(Input(links: []));
		AssertAllNull(result);
		Assert.Contains("accepted_youtube_links_missing", result.Limitations);
	}

	[Fact]
	public void PublicationWindowsAreOpenAtStartAndClosedAtEndAndCountDistinctChannels()
	{
		ExternalContentDto[] content = [Content("a", s_anchor, "A"), Content("b", s_anchor.AddDays(-1), "A"),
			Content("c", s_anchor.AddDays(-7).AddTicks(1), "B"), Content("d", s_anchor.AddDays(-7), "A"),
			Content("e", s_anchor.AddDays(-14).AddTicks(1), "C"), Content("f", s_anchor.AddDays(-14), null)];
		YouTubeIndicatorsDto result = Build(Input(content: content, links: content.Select(item => Link(item.Id)).ToArray()));
		Assert.Equal(3, result.NewContentCount7d);
		Assert.Equal(2, result.DistinctChannels7d);
		Assert.Equal(2, result.PreviousDistinctChannels7d);
		Assert.Equal(0, result.CreatorBreadthGrowth7d);
		Assert.Contains("current_channel_assignment_applied_to_both_publication_windows", result.Limitations);
		Assert.Contains("channel_ids_do_not_identify_independent_people", result.Limitations);
	}

	[Theory]
	[InlineData(-1, false, true)]
	[InlineData(-8, true, false)]
	[InlineData(-20, true, true)]
	public void MissingChannelOnlyInvalidatesContributingWindows(int ageDays, bool currentKnown, bool previousKnown)
	{
		YouTubeIndicatorsDto result = Build(Input(content: [Content(published: s_anchor.AddDays(ageDays), channel: null)]));
		Assert.NotNull(result.NewContentCount7d);
		Assert.Equal(currentKnown, result.DistinctChannels7d.HasValue);
		Assert.Equal(previousKnown, result.PreviousDistinctChannels7d.HasValue);
		Assert.Equal(currentKnown && previousKnown, result.CreatorBreadthGrowth7d.HasValue);
	}

	[Fact]
	public void NegativeCreatorBreadthGrowthIsPreserved()
	{
		ExternalContentDto[] content = [Content("a", s_anchor.AddDays(-8), "A"), Content("b", s_anchor.AddDays(-9), "B")];
		YouTubeIndicatorsDto result = Build(Input(content: content, links: content.Select(item => Link(item.Id)).ToArray()));
		Assert.Equal(-2, result.CreatorBreadthGrowth7d);
	}

	[Theory]
	[InlineData("missing")]
	[InlineData("stale")]
	[InlineData("future")]
	[InlineData("published_future")]
	[InlineData("non_utc")]
	public void InvalidMetadataDoesNotInvalidateIndependentViewPair(string mode)
	{
		ExternalContentDto content = Content();
		content = mode switch
		{
			"missing" => content with { PublishedAtUtc = null },
			"stale" => content with { MetadataObservedAtUtc = s_anchor.AddMinutes(-15).AddTicks(-1) },
			"future" => content with { MetadataObservedAtUtc = s_anchor.AddTicks(1) },
			"published_future" => content with { PublishedAtUtc = s_anchor.AddTicks(1) },
			_ => content with { PublishedAtUtc = DateTime.SpecifyKind(s_anchor.AddDays(-1), DateTimeKind.Unspecified) }
		};
		YouTubeIndicatorsDto result = Build(Input(content: [content], observations: Pair()));
		Assert.Equal(100m, result.ActivityViewsPerDay);
		Assert.Null(result.NewContentCount7d);
		Assert.Null(result.DistinctChannels7d);
		Assert.Null(result.CreatorBreadthGrowth7d);
	}

	[Fact]
	public void MetadataFreshnessBoundaryIsInclusive()
	{
		YouTubeIndicatorsDto result = Build(Input(content: [Content() with { MetadataObservedAtUtc = s_anchor.AddMinutes(-15) }]));
		Assert.Equal(1, result.NewContentCount7d);
	}

	[Fact]
	public void RedactedFutureMetadataReportsFutureRatherThanMissingPublication()
	{
		ExternalContentDto content = Content() with { MetadataObservedAtUtc = s_anchor.AddTicks(1), PublishedAtUtc = null,
			ChannelId = null, MetadataProvenance = null };
		YouTubeIndicatorsDto result = Build(Input(content: [content], observations: Pair()));
		Assert.Contains("publication_metadata_future", result.Limitations);
		Assert.DoesNotContain("publication_metadata_missing", result.Limitations);
		Assert.Null(result.NewContentCount7d);
		Assert.Equal(100m, result.ActivityViewsPerDay);
	}

	[Fact]
	public void MetadataMayBeCollectedAfterHistoricalAnchorButNeverAfterCapture()
	{
		AnalysisInput input = Input(content: [Content() with { MetadataObservedAtUtc = s_anchor.AddMinutes(1) }]);
		input = input with { CapturedAtUtc = s_anchor.AddMinutes(2) };
		Assert.Equal(1, Build(input).NewContentCount7d);
	}

	[Fact]
	public void MissingViewsDoesNotInvalidatePublicationCounts()
	{
		YouTubeIndicatorsDto result = Build(Input(observations: []));
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Equal(1, result.NewContentCount7d);
		Assert.Equal(1, result.DistinctChannels7d);
		Assert.Contains("current_views_missing", result.Limitations);
	}

	[Fact]
	public void PartialCoverageNeverSumsOnlyAvailablePairs()
	{
		ExternalContentDto[] content = [Content(), Content("other")];
		YouTubeIndicatorsDto result = Build(Input(content: content, links: content.Select(item => Link(item.Id)).ToArray(), observations: Pair()));
		Assert.Equal(2, result.LinkedVideoCount);
		Assert.Equal(1, result.CompleteViewPairCount);
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Equal(2, result.NewContentCount7d);
		Assert.Contains("incomplete_view_pair_coverage", result.Limitations);
	}

	[Fact]
	public void NewlyPublishedVideoDoesNotReceiveInventedZeroBaseline()
	{
		YouTubeIndicatorsDto result = Build(Input(observations: [Views(700m, s_anchor)]));
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Null(Assert.Single(result.Videos).BaselineViews);
		Assert.Equal(1, result.NewContentCount7d);
		Assert.Contains("baseline_views_missing", result.Limitations);
	}

	[Theory]
	[InlineData(15, true)]
	[InlineData(16, false)]
	public void CurrentFreshnessHasFifteenMinuteBound(int minutes, bool available)
	{
		DateTime current = s_anchor.AddMinutes(-minutes);
		YouTubeIndicatorsDto result = Build(Input(observations: [Views(700m, current), Views(0m, current.AddDays(-7))]));
		Assert.Equal(available, result.ActivityViewsPerDay.HasValue);
	}

	[Theory]
	[InlineData(-15, true)]
	[InlineData(15, true)]
	[InlineData(16, false)]
	public void BaselineToleranceIsInclusive(int offsetMinutes, bool available)
	{
		YouTubeIndicatorsDto result = Build(Input(observations: [Views(700m, s_anchor),
			Views(0m, s_anchor.AddDays(-7).AddMinutes(offsetMinutes))]));
		Assert.Equal(available, result.ActivityViewsPerDay.HasValue);
	}

	[Fact]
	public void EquidistantBaselinesChooseEarlierPoint()
	{
		DateTime earlier = s_anchor.AddDays(-7).AddMinutes(-5);
		YouTubeIndicatorsDto result = Build(Input(observations: [Views(700m, s_anchor), Views(0m, earlier),
			Views(100m, s_anchor.AddDays(-7).AddMinutes(5))]));
		Assert.Equal(earlier, Assert.Single(result.Videos).BaselineViews!.ObservedAtUtc);
	}

	[Theory]
	[InlineData("reset", "views_counter_decreased")]
	[InlineData("conflict", "conflicting_view_measurements")]
	[InlineData("version", "incompatible_adapter_version")]
	public void IntermediateHistoryMustBeConsistent(string mode, string reason)
	{
		ObservationDto[] extra = mode switch
		{
			"reset" => [Views(800m, s_anchor.AddDays(-2))],
			"conflict" => [Views(200m, s_anchor.AddDays(-2)), Views(201m, s_anchor.AddDays(-2))],
			_ => [Views(200m, s_anchor.AddDays(-2)) with { AdapterVersion = "v2" }]
		};
		YouTubeIndicatorsDto result = Build(Input(observations: Pair().Concat(extra).ToArray()));
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Contains(reason, result.Limitations);
		Assert.NotNull(Assert.Single(result.Videos).ElapsedSeconds);
	}

	[Theory]
	[InlineData("different")]
	[InlineData("")]
	[InlineData(" ")]
	public void EndpointAdapterVersionsMustMatchAndBeNonempty(string version)
	{
		YouTubeIndicatorsDto result = Build(Input(observations: [Views(700m, s_anchor),
			Views(0m, s_anchor.AddDays(-7)) with { AdapterVersion = version }]));
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Contains("incompatible_adapter_version", result.Limitations);
	}

	[Fact]
	public void ViewDefinitionEpochRejectsPreChangeEndpoint()
	{
		DateTime anchor = new(2026, 8, 31, 12, 0, 0, DateTimeKind.Utc);
		AnalysisInput input = Input(observations: [Views(700m, anchor), Views(0m, anchor.AddDays(-7))]);
		input = input with { CapturedAtUtc = anchor, PeriodEndUtc = anchor, PeriodStartUtc = anchor.AddDays(-7),
			ExternalContent = [Content() with { PersistedAtUtc = anchor.AddDays(-20), ExpiresAtUtc = anchor.AddDays(20),
				PublishedAtUtc = anchor.AddDays(-10), MetadataObservedAtUtc = anchor }],
			Classifications = [Link(s_contentId) with { PersistedAtUtc = anchor.AddDays(-10), ReviewedAtUtc = anchor.AddDays(-9),
				ExpiresAtUtc = anchor.AddDays(20) }] };
		YouTubeIndicatorsDto result = Build(input);
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Contains("incompatible_view_count_definition", result.Limitations);
	}

	[Theory]
	[InlineData("regional")]
	[InlineData("fractional")]
	[InlineData("future_collection")]
	[InlineData("wrong_unit")]
	[InlineData("windowed")]
	[InlineData("negative")]
	public void InvalidObservationsNeverBecomeViewEndpoints(string mode)
	{
		ObservationDto current = Views(700m, s_anchor);
		current = mode switch
		{
			"regional" => current with { Region = "US" },
			"fractional" => current with { Value = 1.5m },
			"future_collection" => current with { CollectedAtUtc = s_anchor.AddTicks(1) },
			"wrong_unit" => current with { UnitScale = "thousands" },
			"windowed" => current with { WindowStartUtc = s_anchor.AddDays(-1) },
			_ => current with { Value = -1m }
		};
		YouTubeIndicatorsDto result = Build(Input(observations: [current, Views(0m, s_anchor.AddDays(-7))]));
		Assert.Null(result.ActivityViewsPerDay);
	}

	[Fact]
	public void ConflictingCurrentValuesRemainUnknown()
	{
		YouTubeIndicatorsDto result = Build(Input(observations: Pair().Append(Views(701m, s_anchor)).ToArray()));
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Contains("conflicting_view_measurements", result.Limitations);
	}

	[Theory]
	[InlineData("source")]
	[InlineData("region")]
	[InlineData("language")]
	public void UnsupportedRequestScopesLeaveAllIndicatorsUnknown(string mode)
	{
		AnalysisInput input = Input(observations: Pair());
		input = input with { Request = input.Request with { SourceIds = mode == "source" ? ["roblox"] : ["youtube"],
			Regions = mode == "region" ? ["US"] : [], Languages = mode == "language" ? ["en"] : [] } };
		AssertAllNull(Build(input));
	}

	[Theory]
	[InlineData("pending")]
	[InlineData("expired")]
	[InlineData("unreviewed")]
	[InlineData("future_review")]
	[InlineData("future_persistence")]
	public void OnlyLiveAcceptedReviewedLinksAtCaptureCanContribute(string mode)
	{
		ClassificationSuggestionDto link = Link(s_contentId);
		link = mode switch
		{
			"pending" => link with { Status = "proposed" },
			"expired" => link with { ExpiresAtUtc = s_anchor },
			"unreviewed" => link with { ReviewedAtUtc = null },
			"future_review" => link with { ReviewedAtUtc = s_anchor.AddTicks(1) },
			_ => link with { PersistedAtUtc = s_anchor.AddTicks(1) }
		};
		AssertAllNull(Build(Input(links: [link], observations: Pair())));
	}

	[Fact]
	public void MissingLinkedMetadataCannotSilentlyDisappearFromCoverage()
	{
		YouTubeIndicatorsDto result = Build(Input(links: [Link(s_contentId), Link(Guid.NewGuid())], observations: Pair()));
		AssertAllNull(result);
		Assert.Equal(1, result.CompleteViewPairCount);
		Assert.Contains("linked_content_metadata_missing", result.Limitations);
	}

	[Fact]
	public void AbsentOptionalInputsPreserveLegacyNullSemantics()
	{
		AssertAllNull(Build(Input() with { ExternalContent = null, ExternalObservations = null }));
	}

	[Fact]
	public void ExpiredMetadataIsNotACompleteCorpus()
	{
		AssertAllNull(Build(Input(content: [Content() with { ExpiresAtUtc = s_anchor }], observations: Pair())));
	}

	[Fact]
	public void KnownOtherProvidersAreIgnoredWithoutMakingYoutubeIncomplete()
	{
		ExternalContentDto other = Content("other") with { SourceId = "tiktok" };
		YouTubeIndicatorsDto result = Build(Input(content: [Content(), other], links: [Link(s_contentId), Link(other.Id)], observations: Pair()));
		Assert.Equal(1, result.LinkedVideoCount);
		Assert.Equal(100m, result.ActivityViewsPerDay);
		Assert.Equal(1, result.NewContentCount7d);
	}

	[Fact]
	public void DuplicateEntitiesAndLinksDoNotDoubleCountButSharedGameAttributionIsIndependent()
	{
		ExternalContentDto original = Content();
		ExternalContentDto duplicate = original with { Id = Guid.Parse("10000000-0000-0000-0000-000000000002") };
		ClassificationSuggestionDto first = Link(original.Id);
		AnalysisInput input = Input(content: [original, original, duplicate], links: [first, first, Link(duplicate.Id), Link(original.Id, "2")],
			observations: Pair().Concat(Pair()).ToArray());
		IReadOnlyDictionary<long, YouTubeIndicatorsDto> result = YouTubeIndicatorBuilder.Build(input);
		Assert.Equal(2, result.Count);
		Assert.All(result.Values, item => Assert.Equal(100m, item.ActivityViewsPerDay));
		Assert.All(result.Values, item => Assert.Equal(1, item.NewContentCount7d));
		Assert.Equal(2, Assert.Single(result[1].Videos).LinkIds.Count);
	}

	[Fact]
	public void ConflictingPublicationMetadataDoesNotBecomeAnArbitraryCount()
	{
		ExternalContentDto content = Content();
		YouTubeIndicatorsDto result = Build(Input(content: [content, content with { PublishedAtUtc = s_anchor.AddDays(-9) }], observations: Pair()));
		Assert.Null(result.NewContentCount7d);
		Assert.Equal(100m, result.ActivityViewsPerDay);
		Assert.Contains("conflicting_publication_metadata", result.Limitations);
	}

	[Fact]
	public void AggregateDecimalOverflowReturnsNullWithFullCoverage()
	{
		ExternalContentDto[] content = Enumerable.Range(0, 8).Select(index => Content($"v{index}")).ToArray();
		ObservationDto[] observations = content.SelectMany(item => new[] { Views(decimal.MaxValue, s_anchor, item.ExternalEntityId),
			Views(0m, s_anchor.AddDays(-7), item.ExternalEntityId) }).ToArray();
		YouTubeIndicatorsDto result = Build(Input(content: content, links: content.Select(item => Link(item.Id)).ToArray(), observations: observations));
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Equal(8, result.CompleteViewPairCount);
		Assert.Contains("views_activity_overflow", result.Limitations);
	}

	[Fact]
	public void InputOrderingDoesNotChangeSerializedEvidence()
	{
		ExternalContentDto[] content = [Content(), Content("other", s_anchor.AddDays(-8), "B")];
		AnalysisInput input = Input(content: content, links: content.Select(item => Link(item.Id)).ToArray(),
			observations: Pair().Concat(Pair("other")).ToArray());
		AnalysisInput reversed = input with { ExternalContent = input.ExternalContent!.Reverse().ToArray(),
			ExternalObservations = input.ExternalObservations!.Reverse().ToArray(), Classifications = input.Classifications!.Reverse().ToArray() };
		Assert.Equal(JsonSerializer.Serialize(Build(input)), JsonSerializer.Serialize(Build(reversed)));
	}

	private static YouTubeIndicatorsDto Build(AnalysisInput input) => YouTubeIndicatorBuilder.Build(input)[1];

	private static void AssertAllNull(YouTubeIndicatorsDto result)
	{
		Assert.Null(result.ActivityViewsPerDay);
		Assert.Null(result.NewContentCount7d);
		Assert.Null(result.DistinctChannels7d);
		Assert.Null(result.PreviousDistinctChannels7d);
		Assert.Null(result.CreatorBreadthGrowth7d);
	}

	private static AnalysisInput Input(IReadOnlyList<ExternalContentDto>? content = null,
		IReadOnlyList<ClassificationSuggestionDto>? links = null, IReadOnlyList<ObservationDto>? observations = null) => new(
		new AnalysisJobRequestDto("7d", ["roblox", "youtube"], [], [], new AnalysisFilterDto([], null, null), "normal"),
		s_anchor, s_anchor.AddDays(-7), s_anchor, s_anchor.AddDays(30),
		[new GameListItemDto(1, "One", "Developer", null, null, null, null, null, null, null, "unknown", "low"),
			new GameListItemDto(2, "Two", "Developer", null, null, null, null, null, null, null, "unknown", "low")], [],
		links ?? [Link(s_contentId)], content ?? [Content()], observations ?? []);

	private static ExternalContentDto Content(string externalId = "video", DateTime? published = null, string? channel = "channel") => new(
		externalId == "video" ? s_contentId : GuidFromText(externalId), "youtube", externalId, "video", $"Title {externalId}", null,
		s_anchor.AddDays(-20), s_anchor.AddDays(25), published ?? s_anchor.AddDays(-1), channel, s_anchor, "test_metadata");

	private static Guid GuidFromText(string text) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

	private static ClassificationSuggestionDto Link(Guid id, string game = "1") => new(Guid.NewGuid(), "external_entity", id.ToString(),
		"game_link", game, "high", "manual", "accepted", null, "reviewer", s_anchor.AddDays(-10), null,
		s_anchor.AddDays(-11), s_anchor.AddDays(30));

	private static ObservationDto Views(decimal value, DateTime at, string externalId = "video") => new("youtube", externalId, "video", "views",
		value, "count", at, at, at, at, null, null, "observed", "test_provenance", "youtube-v1");

	private static ObservationDto[] Pair(string externalId = "video") => [Views(700m, s_anchor, externalId), Views(0m, s_anchor.AddDays(-7), externalId)];
}
