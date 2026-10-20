using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Monitoring;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GameQualificationEvaluatorTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static GrowthPoint[] Points(decimal start, decimal step, int count = 57) =>
        Enumerable.Range(0, count).Select(index => new GrowthPoint(
            Now.AddHours(-(count - 1 - index) * 6), start + step * index)).ToArray();

    [Fact]
    public void MissingHistoryDoesNotProduceStagnationOrReserve()
    {
        GrowthQualification result = GameQualificationEvaluator.Evaluate(
            [new(Now, 3)], [new(Now, 200)], Now);
        Assert.Equal("undetermined", result.Status);
        var decision = CandidateObservationPolicy.Decide(null, null, result, [], [], false, Now);
        Assert.Equal("active", decision.Mode);
    }

    [Fact]
    public void ConfirmedVisitsRateAloneRestoresActiveMonitoring()
    {
        var ccu = Points(5, 0);
        var visits = new List<GrowthPoint>();
        decimal accumulated = 0;
        for (int index = 0; index < 57; index++)
        {
            visits.Add(new GrowthPoint(Now.AddHours(-(56 - index) * 6), accumulated));
            accumulated += index >= 52 ? 30 : 2;
        }
        GrowthQualification result = GameQualificationEvaluator.Evaluate(ccu, visits, Now);
        Assert.Equal("rising", result.Status);
        Assert.Equal("confirmed_rise", result.VisitsSignal);
        Assert.NotEqual("confirmed_rise", result.CcuSignal);
        Assert.Equal("active", CandidateObservationPolicy.Decide("reserve", Now.AddDays(-2),
            result, ccu, visits, false, Now).Mode);
    }

    [Fact]
    public void SevenDayLowActivityWithFullHistoryMayEnterReserve()
    {
        var ccu = Points(3, 0);
        var visits = Points(100, 2);
        GrowthQualification result = GameQualificationEvaluator.Evaluate(ccu, visits, Now);
        Assert.Equal("stable_low", result.Status);
        Assert.Equal("reserve", CandidateObservationPolicy.Decide("active", Now.AddDays(-10),
            result, ccu, visits, false, Now).Mode);
    }

    [Fact]
    public void ChartsFollowUpCannotBeDemotedByNewLifecycle()
    {
        var ccu = Points(3, 0);
        var visits = Points(100, 2);
        var qualification = GameQualificationEvaluator.Evaluate(ccu, visits, Now);
        Assert.Equal("charts", CandidateObservationPolicy.Decide("reserve", Now.AddDays(-7),
            qualification, ccu, visits, true, Now).Mode);
    }

    [Fact]
    public void OneCoarseJumpRequiresProbeNotImmediatePromotion()
    {
        var qualification = GameQualificationEvaluator.Evaluate([new(Now, 40)], [new(Now, 100)], Now);
        GrowthPoint[] ccu = [new(Now.AddDays(-1), 5), new(Now, 40)];
        var decision = CandidateObservationPolicy.Decide("reserve", Now.AddDays(-4),
            qualification, ccu, [], false, Now);
        Assert.Equal("probe", decision.Mode);
    }

    [Fact]
    public void InterruptedProbeMustNotReturnToReserveWithoutComparableData()
    {
        var qualification = GameQualificationEvaluator.Evaluate([], [], Now);
        var decision = CandidateObservationPolicy.Decide("probe", Now.AddDays(-4),
            qualification, [], [], false, Now);
        Assert.Equal("probe", decision.Mode);
    }

    [Fact]
    public void OneVisitsIncrementSpikeDoesNotEstablishSustainedGrowth()
    {
        var visits = Points(100, 2);
        // A single large six-hour increment raises the daily total but fails corroboration.
        decimal starting = visits[^5].Value;
        visits[^4] = new GrowthPoint(visits[^4].ObservedAtUtc, starting + 150);
        visits[^3] = new GrowthPoint(visits[^3].ObservedAtUtc, starting + 150);
        visits[^2] = new GrowthPoint(visits[^2].ObservedAtUtc, starting + 150);
        visits[^1] = new GrowthPoint(visits[^1].ObservedAtUtc, starting + 150);
        GrowthQualification qualification = GameQualificationEvaluator.Evaluate(Points(5, 0), visits, Now);
        Assert.NotEqual("confirmed_rise", qualification.VisitsSignal);
        Assert.NotEqual("rising", qualification.Status);
    }

    [Fact]
    public void OneCcuSpikeDoesNotEstablishSustainedGrowth()
    {
        var ccu = Points(2, 0);
        ccu[^1] = new GrowthPoint(Now, 500);
        GrowthQualification result = GameQualificationEvaluator.Evaluate(ccu, Points(100, 2), Now);
        Assert.NotEqual("rising", result.Status);
    }
}
