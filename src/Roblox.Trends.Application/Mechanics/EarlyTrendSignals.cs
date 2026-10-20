using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

/// <summary>
/// Draft, deterministic evidence policy. A signal is a research lead, never a forecast.
/// No score is returned: missing observations and concentrated growth must stay explicit.
/// </summary>
public static class EarlyTrendSignalPolicy
{
    public const string Version = "roblox-early-label-signal-v1-draft";
    public const int HistorySnapshots = 3;
    public const int RecentGameDays = 14;
    public const int MinimumEligibleGames = 3;
    public const int MinimumRisingGames = 3;
    public const int MinimumDistinctRisingDeveloperNames = 2;
    public const int MinimumRecentGames = 2;
    public const int MinimumAcceleratingGames = 2;
    public const decimal MaximumTopPositiveDeltaSharePercent = 75m;
    public const int MaximumReadGames = MechanicTrendPolicy.MaximumCatalogGames;
    public const int MaximumRelations = MechanicTrendPolicy.MaximumLabelRelations;
    public const int MaximumLabels = MechanicTrendPolicy.MaximumDistinctLabels;
}

public sealed record EarlySignalGame(
    long UniverseId,
    string? DeveloperName,
    DateTime? CreatedAtUtc,
    IReadOnlyList<GrowthWindow> Windows);

public sealed record EarlySignalSnapshot(
    DateTime AtUtc,
    string Status,
    int TotalGames,
    int MetricEligibleGames,
    int UnknownGames,
    int RisingGames,
    int FallingGames,
    int UnchangedGames,
    int PercentEligibleGames,
    decimal? MedianPercent,
    int GamesWithKnownCreationDate,
    int RecentGames,
    int RisingGamesWithDeveloperName,
    int DistinctRisingDeveloperNames,
    int AccelerationEligibleGames,
    int AcceleratingGames,
    decimal? TopPositiveDeltaSharePercent,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Cautions);

public sealed record EarlySignalLabel(
    string Label,
    string CurrentStatus,
    bool NewlyEmergingComparedWithPreviousDay,
    IReadOnlyList<EarlySignalSnapshot> History);

public sealed record EarlySignalReport(
    string Status,
    string LabelType,
    string Metric,
    string Unit,
    int Days,
    DateTime AsOfUtc,
    string PolicyVersion,
    string GrowthPolicyVersion,
    string MembershipScope,
    string HistoryMethod,
    int? CatalogGames,
    int? AcceptedLabeledGames,
    IReadOnlyList<EarlySignalLabel> Signals);

public interface IEarlyTrendSignalReader
{
    Task<EarlySignalReport> ReadAsync(string labelType, string metric, int days,
        DateTime asOfUtc, CancellationToken cancellationToken);
}

/// <summary>Pure snapshot classification over retained evidence, with no I/O or AI inference.</summary>
public static class EarlyTrendSignalEvaluator
{
    public static EarlySignalLabel Evaluate(string label, string metric, int days, DateTime asOfUtc,
        IReadOnlyList<EarlySignalGame> games)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(games);
        if (metric is not ("visits" or "ccu") || !GameGrowthPolicy.PeriodsInDays.Contains(days))
            throw new ArgumentException("Unsupported signal metric or period.");
        if (asOfUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("asOfUtc must be UTC", nameof(asOfUtc));

        var history = new List<EarlySignalSnapshot>(EarlyTrendSignalPolicy.HistorySnapshots);
        for (int snapshotIndex = 0; snapshotIndex < EarlyTrendSignalPolicy.HistorySnapshots; snapshotIndex++)
        {
            DateTime atUtc = asOfUtc.AddDays(snapshotIndex - (EarlyTrendSignalPolicy.HistorySnapshots - 1));
            history.Add(EvaluateSnapshot(metric, atUtc, snapshotIndex, games));
        }

        bool emergingNow = history[^1].Status == "emerging_candidate";
        bool emergingYesterday = history[^2].Status == "emerging_candidate";
        return new EarlySignalLabel(label, history[^1].Status, emergingNow && !emergingYesterday, history);
    }

    private static EarlySignalSnapshot EvaluateSnapshot(string metric, DateTime atUtc,
        int snapshotIndex, IReadOnlyList<EarlySignalGame> games)
    {
        var visible = games.Where(game => game.CreatedAtUtc is null || game.CreatedAtUtc <= atUtc)
            .GroupBy(game => game.UniverseId).Select(group => group.First()).ToArray();
        var eligible = visible.Where(game => game.Windows.Count > snapshotIndex
            && game.Windows[snapshotIndex] is { Status: "complete", Change: not null }).ToArray();
        var rising = eligible.Where(game => game.Windows[snapshotIndex].Change!.Difference > 0).ToArray();
        int falling = eligible.Count(game => game.Windows[snapshotIndex].Change!.Difference < 0);
        int unchanged = eligible.Length - rising.Length - falling;
        int namedRising = rising.Count(game => !string.IsNullOrWhiteSpace(game.DeveloperName));
        int differentNames = rising.Select(game => game.DeveloperName?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int creationKnown = visible.Count(game => game.CreatedAtUtc is not null);
        int recent = visible.Count(game => game.CreatedAtUtc is DateTime created
            && created >= atUtc.AddDays(-EarlyTrendSignalPolicy.RecentGameDays));
        int accelerationEligible = metric == "visits" ? eligible.Count(game =>
            game.Windows[snapshotIndex].VisitsRateChangePercent.HasValue) : 0;
        int accelerating = metric == "visits" ? eligible.Count(game =>
            game.Windows[snapshotIndex].VisitsRateChangePercent is > 0) : 0;
        decimal[] percents = eligible.Select(game => game.Windows[snapshotIndex].Change!.Percent)
            .Where(value => value.HasValue).Select(value => value!.Value).Order().ToArray();
        decimal? median = percents.Length == 0 ? null : percents.Length % 2 == 1
            ? percents[percents.Length / 2]
            : percents[(percents.Length / 2) - 1] / 2m + percents[percents.Length / 2] / 2m;
        decimal? topShare = CalculateTopPositiveShare(rising, snapshotIndex);

        bool coverage = eligible.Length >= EarlyTrendSignalPolicy.MinimumEligibleGames
            && eligible.Length * 2 >= visible.Length;
        bool broadGrowth = rising.Length >= EarlyTrendSignalPolicy.MinimumRisingGames
            && rising.Length * 5 >= eligible.Length * 3
            && differentNames >= EarlyTrendSignalPolicy.MinimumDistinctRisingDeveloperNames
            && median is > 0;
        bool concentrated = topShare is null || topShare > EarlyTrendSignalPolicy.MaximumTopPositiveDeltaSharePercent;
        bool accelerationSupported = metric == "ccu"
            || accelerating >= EarlyTrendSignalPolicy.MinimumAcceleratingGames;
        bool emerging = coverage && broadGrowth && !concentrated
            && recent >= EarlyTrendSignalPolicy.MinimumRecentGames && accelerationSupported;
        string status = !coverage ? "insufficient_data"
            : emerging ? "emerging_candidate"
            : rising.Length >= 2 && median is > 0 ? "watch" : "no_signal";

        var evidence = new List<string>();
        if (coverage) evidence.Add("sufficient_comparable_windows");
        if (rising.Length >= EarlyTrendSignalPolicy.MinimumRisingGames) evidence.Add("multiple_games_rising");
        if (differentNames >= EarlyTrendSignalPolicy.MinimumDistinctRisingDeveloperNames) evidence.Add("multiple_developer_display_names");
        if (recent >= EarlyTrendSignalPolicy.MinimumRecentGames) evidence.Add("multiple_recent_creations");
        if (accelerating >= EarlyTrendSignalPolicy.MinimumAcceleratingGames) evidence.Add("multiple_visits_rates_accelerating");
        if (topShare is <= EarlyTrendSignalPolicy.MaximumTopPositiveDeltaSharePercent) evidence.Add("positive_growth_not_dominated_by_one_game");

        var blockingReasons = new List<string>();
        if (!coverage) blockingReasons.Add("too_few_complete_windows_or_low_coverage");
        if (rising.Length < EarlyTrendSignalPolicy.MinimumRisingGames
            || rising.Length * 5 < eligible.Length * 3) blockingReasons.Add("insufficient_breadth_of_growth");
        if (differentNames < EarlyTrendSignalPolicy.MinimumDistinctRisingDeveloperNames)
            blockingReasons.Add("insufficient_distinct_rising_developer_names");
        if (median is not > 0) blockingReasons.Add("median_growth_not_positive_or_unavailable");
        if (concentrated) blockingReasons.Add("positive_growth_concentrated_or_unavailable");
        if (recent < EarlyTrendSignalPolicy.MinimumRecentGames) blockingReasons.Add("insufficient_recently_created_games");
        if (!accelerationSupported) blockingReasons.Add("visits_acceleration_not_confirmed");

        var cautions = new List<string> { "current_label_membership_not_historic_membership", "developer_display_names_not_verified_owner_ids" };
        if (!coverage) cautions.Add("insufficient_metric_coverage");
        if (creationKnown < visible.Length) cautions.Add("some_creation_dates_missing");
        if (namedRising < rising.Length) cautions.Add("some_rising_games_lack_developer_name");
        if (concentrated) cautions.Add("growth_concentrated_or_share_unavailable");
        if (metric == "visits" && accelerationEligible < rising.Length) cautions.Add("some_previous_rate_windows_unavailable");
        if (metric == "ccu") cautions.Add("ccu_rate_acceleration_not_calculated");

        return new EarlySignalSnapshot(atUtc, status, visible.Length, eligible.Length,
            visible.Length - eligible.Length, rising.Length, falling, unchanged,
            percents.Length, median, creationKnown, recent, namedRising, differentNames,
            accelerationEligible, accelerating, topShare, evidence, blockingReasons, cautions);
    }

    private static decimal? CalculateTopPositiveShare(IReadOnlyList<EarlySignalGame> rising, int index)
    {
        if (rising.Count == 0) return null;
        try
        {
            decimal sum = 0m;
            decimal max = 0m;
            foreach (EarlySignalGame game in rising)
            {
                decimal delta = game.Windows[index].Change!.Difference;
                sum += delta;
                max = Math.Max(max, delta);
            }
            return sum == 0 ? null : 100m * (max / sum);
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
