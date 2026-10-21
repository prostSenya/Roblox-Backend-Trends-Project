using System.Globalization;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Analysis;

public static class YouTubeIndicatorBuilder
{
	private const string Scope = "tracked_accepted_linked_youtube_videos";
	private static readonly TimeSpan s_tolerance = TimeSpan.FromMinutes(15);
	private static readonly DateTime s_viewDefinitionStartUtc = new(2026, 8, 25, 0, 0, 0, DateTimeKind.Utc);

	public static IReadOnlyDictionary<long, YouTubeIndicatorsDto> Build(AnalysisInput input)
	{
		ArgumentNullException.ThrowIfNull(input);
		return input.Games.Select(game => game.UniverseId).Distinct().Order()
			.ToDictionary(id => id, id => BuildGame(input, id));
	}

	private static YouTubeIndicatorsDto BuildGame(AnalysisInput input, long universeId)
	{
		DateTime anchor = input.PeriodEndUtc;
		var limitations = new List<string> { "tracked_corpus_not_youtube_population", "channel_ids_do_not_identify_independent_people",
			"current_channel_assignment_applied_to_both_publication_windows" };
		if (!input.Request.SourceIds.Contains("youtube", StringComparer.Ordinal))
		{
			limitations.Add("youtube_source_not_selected");
			return Result(anchor, limitations);
		}
		if (input.Request.Regions.Length != 0 || input.Request.Languages.Length != 0)
		{
			limitations.Add("youtube_global_scope_required");
			return Result(anchor, limitations);
		}

		ClassificationSuggestionDto[] links = (input.Classifications ?? [])
			.Where(link => link.Status == "accepted" && link.TargetKind == "external_entity" && link.LabelType == "game_link"
				&& link.LabelValue == universeId.ToString(CultureInfo.InvariantCulture)
				&& IsUtc(link.PersistedAtUtc) && link.PersistedAtUtc <= input.CapturedAtUtc
				&& IsUtc(link.ExpiresAtUtc) && link.ExpiresAtUtc > input.CapturedAtUtc
				&& link.ReviewedAtUtc is DateTime reviewed && IsUtc(reviewed) && reviewed <= input.CapturedAtUtc)
			.OrderBy(link => link.Id).ToArray();
		if (input.ExternalContent is null)
		{
			limitations.Add("linked_content_metadata_missing");
			return Result(anchor, limitations);
		}

		var contentById = input.ExternalContent.Where(content => IsUtc(content.PersistedAtUtc) && content.PersistedAtUtc <= input.CapturedAtUtc
			&& IsUtc(content.ExpiresAtUtc) && content.ExpiresAtUtc > input.CapturedAtUtc).ToLookup(content => content.Id);
		bool unknownContent = links.Any(link => !Guid.TryParse(link.TargetId, out Guid id) || !contentById[id].Any());
		if (unknownContent)
		{
			limitations.Add("linked_content_metadata_missing");
		}
		var linkedContent = links.Where(link => Guid.TryParse(link.TargetId, out _))
			.SelectMany(link => contentById[Guid.Parse(link.TargetId)].Select(content => (Content: content, Link: link)))
			.Where(item => item.Content.SourceId == "youtube" && item.Content.EntityKind == "video")
			.GroupBy(item => item.Content.ExternalEntityId, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal);
		var videos = new List<YouTubeVideoEvidenceDto>();
		bool publicationComplete = !unknownContent;
		bool currentChannelsComplete = true;
		bool previousChannelsComplete = true;
		int newCount = 0;
		var currentChannels = new HashSet<string>(StringComparer.Ordinal);
		var previousChannels = new HashSet<string>(StringComparer.Ordinal);
		foreach (var group in linkedContent)
		{
			var videoLimitations = new List<string>();
			ExternalContentDto[] metadata = group.Select(item => item.Content).Distinct().ToArray();
			ExternalContentDto content = metadata.OrderByDescending(item => item.MetadataObservedAtUtc).ThenBy(item => item.Id)
				.ThenBy(item => item.PublishedAtUtc).ThenBy(item => item.ChannelId, StringComparer.Ordinal)
				.ThenBy(item => item.Title, StringComparer.Ordinal).ThenBy(item => item.Url, StringComparer.Ordinal)
				.ThenBy(item => item.MetadataProvenance, StringComparer.Ordinal).ThenBy(item => item.PersistedAtUtc)
				.ThenBy(item => item.ExpiresAtUtc).First();
			bool publicationValid = ValidatePublication(content, metadata, input, videoLimitations);
			publicationComplete &= publicationValid;
			if (publicationValid)
			{
				DateTime published = content.PublishedAtUtc!.Value;
				if (published > anchor.AddDays(-7))
				{
					newCount++;
					if (string.IsNullOrWhiteSpace(content.ChannelId))
					{
						currentChannelsComplete = false;
						videoLimitations.Add("publication_channel_missing");
					}
					else
					{
						currentChannels.Add(content.ChannelId);
					}
				}
				else if (published > anchor.AddDays(-14))
				{
					if (string.IsNullOrWhiteSpace(content.ChannelId))
					{
						previousChannelsComplete = false;
						videoLimitations.Add("publication_channel_missing");
					}
					else
					{
						previousChannels.Add(content.ChannelId);
					}
				}
			}
			(ObservationDto? current, ObservationDto? baseline, decimal? elapsed, decimal? rate) = BuildViewPair(
				input, content.ExternalEntityId, videoLimitations);
			videos.Add(new YouTubeVideoEvidenceDto(content, group.Select(item => item.Link.Id).Distinct().Order().ToArray(),
				current, baseline, elapsed, rate, Ordered(videoLimitations)));
		}

		if (videos.Count == 0)
		{
			limitations.Add("accepted_youtube_links_missing");
			return Result(anchor, limitations);
		}
		int pairCount = videos.Count(video => video.ViewsPerDay.HasValue);
		decimal? activity = null;
		if (pairCount == videos.Count && !unknownContent)
		{
			try
			{
				activity = videos.Sum(video => video.ViewsPerDay!.Value);
			}
			catch (OverflowException)
			{
				limitations.Add("views_activity_overflow");
			}
		}
		else
		{
			limitations.Add("incomplete_view_pair_coverage");
		}
		limitations.AddRange(videos.SelectMany(video => video.Limitations));
		int? currentBreadth = publicationComplete && currentChannelsComplete ? currentChannels.Count : null;
		int? previousBreadth = publicationComplete && previousChannelsComplete ? previousChannels.Count : null;
		return new YouTubeIndicatorsDto(Scope, anchor.AddDays(-7), anchor, anchor.AddDays(-14), videos.Count, pairCount, activity,
			publicationComplete ? newCount : null, currentBreadth, previousBreadth,
			currentBreadth.HasValue && previousBreadth.HasValue ? currentBreadth.Value - previousBreadth.Value : null,
			videos.ToArray(), Ordered(limitations));
	}

	private static bool ValidatePublication(ExternalContentDto content, IReadOnlyList<ExternalContentDto> metadata,
		AnalysisInput input, List<string> limitations)
	{
		if (content.MetadataObservedAtUtc is not DateTime observed || !IsUtc(observed))
		{
			limitations.Add("publication_metadata_missing");
			return false;
		}
		if (observed > input.CapturedAtUtc)
		{
			limitations.Add("publication_metadata_future");
			return false;
		}
		if (content.PublishedAtUtc is not DateTime published || !IsUtc(published))
		{
			limitations.Add("publication_metadata_missing");
			return false;
		}
		if (published > input.PeriodEndUtc || published > observed)
		{
			limitations.Add("publication_metadata_future");
			return false;
		}
		if (observed < input.PeriodEndUtc - s_tolerance)
		{
			limitations.Add("publication_metadata_stale");
			return false;
		}
		if (metadata.Where(item => item.MetadataObservedAtUtc == observed)
			.Select(item => (item.PublishedAtUtc, item.ChannelId)).Distinct().Count() != 1)
		{
			limitations.Add("conflicting_publication_metadata");
			return false;
		}
		return true;
	}

	internal static (ObservationDto? Current, ObservationDto? Baseline, decimal? Elapsed, decimal? Rate) BuildViewPair(
		AnalysisInput input, string externalId, List<string> limitations)
	{
		ObservationDto[] observations = (input.ExternalObservations ?? []).Where(point => point.SourceId == "youtube"
			&& point.ExternalEntityId == externalId && point.EntityKind == "video" && point.MetricKey == "views"
			&& point.UnitScale == "count" && point.DataQuality == "observed" && point.Value >= 0m && decimal.Truncate(point.Value) == point.Value
			&& IsUtc(point.ObservedAtUtc) && IsUtc(point.CollectedAtUtc) && IsUtc(point.WindowStartUtc) && IsUtc(point.WindowEndUtc)
			&& point.WindowStartUtc == point.ObservedAtUtc && point.WindowEndUtc == point.ObservedAtUtc
			&& point.ObservedAtUtc <= input.PeriodEndUtc && point.CollectedAtUtc >= point.ObservedAtUtc
			&& point.CollectedAtUtc <= input.CapturedAtUtc && point.Region is null && point.Language is null).ToArray();
		if (observations.Length == 0)
		{
			limitations.Add("current_views_missing");
			return (null, null, null, null);
		}
		DateTime latest = observations.Max(point => point.ObservedAtUtc);
		if (latest < input.PeriodEndUtc - s_tolerance)
		{
			limitations.Add("current_views_stale");
			return (null, null, null, null);
		}
		ObservationDto? current = SelectAtTime(observations, latest, limitations);
		if (current is null)
		{
			return (null, null, null, null);
		}
		DateTime target = latest.AddDays(-7);
		ObservationDto[] candidates = observations.Where(point => point.ObservedAtUtc >= target - s_tolerance
			&& point.ObservedAtUtc <= target + s_tolerance).ToArray();
		if (candidates.Length == 0)
		{
			limitations.Add("baseline_views_missing");
			return (current, null, null, null);
		}
		DateTime nearest = candidates.OrderBy(point => Math.Abs((point.ObservedAtUtc - target).Ticks))
			.ThenBy(point => point.ObservedAtUtc).First().ObservedAtUtc;
		ObservationDto? baseline = SelectAtTime(candidates, nearest, limitations);
		if (baseline is null)
		{
			return (current, null, null, null);
		}
		decimal elapsed = (current.ObservedAtUtc - baseline.ObservedAtUtc).Ticks / (decimal)TimeSpan.TicksPerSecond;
		if (baseline.ObservedAtUtc < s_viewDefinitionStartUtc || current.ObservedAtUtc < s_viewDefinitionStartUtc)
		{
			limitations.Add("incompatible_view_count_definition");
			return (current, baseline, elapsed, null);
		}
		if (string.IsNullOrWhiteSpace(current.AdapterVersion) || baseline.AdapterVersion != current.AdapterVersion
			|| observations.Any(point => point.ObservedAtUtc >= nearest && point.ObservedAtUtc <= latest
				&& point.AdapterVersion != current.AdapterVersion))
		{
			limitations.Add("incompatible_adapter_version");
			return (current, baseline, elapsed, null);
		}
		decimal previous = baseline.Value;
		foreach (var group in observations.Where(point => point.ObservedAtUtc >= nearest && point.ObservedAtUtc <= latest)
			.GroupBy(point => point.ObservedAtUtc).OrderBy(group => group.Key))
		{
			decimal[] values = group.Select(point => point.Value).Distinct().ToArray();
			if (values.Length != 1)
			{
				limitations.Add("conflicting_view_measurements");
				return (current, baseline, elapsed, null);
			}
			if (values[0] < previous)
			{
				limitations.Add("views_counter_decreased");
				return (current, baseline, elapsed, null);
			}
			previous = values[0];
		}
		try
		{
			decimal rate = (current.Value - baseline.Value) / (elapsed / 86400m);
			return (current, baseline, elapsed, rate);
		}
		catch (OverflowException)
		{
			limitations.Add("views_activity_overflow");
			return (current, baseline, elapsed, null);
		}
	}

	private static ObservationDto? SelectAtTime(IEnumerable<ObservationDto> observations, DateTime observedAtUtc, List<string> limitations)
	{
		ObservationDto[] selected = observations.Where(point => point.ObservedAtUtc == observedAtUtc).ToArray();
		if (selected.Select(point => point.Value).Distinct().Count() != 1)
		{
			limitations.Add("conflicting_view_measurements");
			return null;
		}
		return selected.OrderByDescending(point => point.CollectedAtUtc).ThenBy(point => point.AdapterVersion, StringComparer.Ordinal)
			.ThenBy(point => point.Provenance, StringComparer.Ordinal).First();
	}

	private static YouTubeIndicatorsDto Result(DateTime anchor, IEnumerable<string> limitations) => new(Scope,
		anchor.AddDays(-7), anchor, anchor.AddDays(-14), 0, 0, null, null, null, null, null, [], Ordered(limitations));

	private static bool IsUtc(DateTime value) => value.Kind == DateTimeKind.Utc;

	private static string[] Ordered(IEnumerable<string> limitations) => limitations.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
}
