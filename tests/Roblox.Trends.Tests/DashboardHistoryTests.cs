using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class DashboardHistoryTests
{
	private static readonly DateTime s_now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void ConsecutiveObservedDaysCompareCountsIncludingKnownZeroAndZeroBaseline()
	{
		var previous = Capture(s_now.AddDays(-1), 20);
		var current = Capture(s_now, 0);
		var report = DashboardHistoryPolicy.Build(7, s_now, [previous, current]);
		var today = report.Days[^1];
		Assert.Equal("captured", today.Status);
		Assert.Equal(0, today.Capture!.Values[0].Value);
		Assert.All(today.Changes, change =>
		{
			Assert.Equal(-20m, change.AbsoluteChange);
			Assert.Equal(-100m, change.PercentChange);
			Assert.Equal(previous.DayUtc, change.PreviousDayUtc);
		});
		var fromZero = DashboardHistoryPolicy.Build(7, s_now, [previous with
			{ Values = previous.Values.Select(value => value with { Value = 0 }).ToArray() }, Capture(s_now, 5)]);
		Assert.All(fromZero.Days[^1].Changes, change =>
		{
			Assert.Equal(5m, change.AbsoluteChange);
			Assert.Null(change.PercentChange);
			Assert.Contains("zero_baseline", change.Reasons);
		});
	}

	[Fact]
	public void MissingDaysPolicyChangesAndUnknownsNeverBecomeZeroOrCrossGapComparison()
	{
		var current = Capture(s_now, 5);
		var acrossGap = DashboardHistoryPolicy.Build(7, s_now, [Capture(s_now.AddDays(-2), 2), current]);
		Assert.Equal("not_captured", acrossGap.Days[^2].Status);
		Assert.Null(acrossGap.Days[^2].Capture);
		Assert.All(acrossGap.Days[^1].Changes, change => Assert.Contains("previous_day_not_captured", change.Reasons));
		var previous = Capture(s_now.AddDays(-1), 2);
		var changed = DashboardHistoryPolicy.Build(7, s_now, [previous with { PolicyVersion = "older-policy" }, current]);
		Assert.All(changed.Days[^1].Changes, change => Assert.Contains("scope_or_policy_changed", change.Reasons));
		var unknown = DashboardHistoryPolicy.Build(7, s_now, [previous, current with
			{ Values = current.Values.Select(value => value with { Value = null, Reasons = ["unavailable"] }).ToArray() }]);
		Assert.All(unknown.Days[^1].Changes, change =>
		{
			Assert.Null(change.AbsoluteChange);
			Assert.Null(change.PercentChange);
			Assert.Contains("value_unknown", change.Reasons);
		});
	}

	[Fact]
	public void UtcBoundariesAndExplicitHistoryLimitPreserveBaselineOutsideVisibleRange()
	{
		DateTime midnight = s_now.Date;
		var report = DashboardHistoryPolicy.Build(7, midnight, [Capture(midnight.AddDays(-7), 2), Capture(midnight.AddDays(-6), 4)]);
		Assert.Equal(7, report.Days.Count);
		Assert.Equal(midnight.AddDays(-6), report.Days[0].DayUtc);
		Assert.Equal(100m, report.Days[0].Changes[0].PercentChange);
		Assert.Equal("not_captured", report.Days[^1].Status);
		Assert.Throws<ArgumentException>(() => DashboardHistoryPolicy.Build(45, s_now, []));
		Assert.Throws<ArgumentException>(() => DashboardHistoryPolicy.Build(7, DateTime.SpecifyKind(s_now, DateTimeKind.Local), []));
		Assert.Throws<ArgumentException>(() => DashboardHistoryPolicy.Build(7, s_now, [Capture(s_now, 1), Capture(s_now, 2)]));
		Assert.False(DashboardHistoryPolicy.IsValidCapture(Capture(s_now, 1) with { StartedAtUtc = midnight.AddMinutes(4) }));
	}

	[Theory]
	[InlineData("historyDays=0")]
	[InlineData("historyDays=31")]
	[InlineData("historyDays=abc")]
	public async Task InvalidHttpQueryDoesNotReachStorage(string query)
	{
		var history = new RecordingHistory();
		using var factory = new DevelopmentApiFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IDashboardHistory>(history)));
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/dashboard/history?" + query);
		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Equal(0, history.Reads);
		Assert.Equal(0, history.Captures);
	}

	[Fact]
	public async Task HttpReadIsNoStoreWithBoundedEmptyDaysAndNeverCallsCapture()
	{
		var history = new RecordingHistory();
		using var factory = new DevelopmentApiFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IDashboardHistory>(history)));
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/dashboard/history?historyDays=30");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.True(response.Headers.CacheControl!.NoStore);
		var report = Assert.IsType<DashboardHistoryDto>(await response.Content.ReadFromJsonAsync<DashboardHistoryDto>());
		Assert.Equal(30, report.Days.Count);
		Assert.All(report.Days, day => Assert.Equal("not_captured", day.Status));
		Assert.Equal(1, history.Reads);
		Assert.Equal(0, history.Captures);
		using var unavailableFactory = new DevelopmentApiFactory();
		using var unavailableClient = unavailableFactory.CreateClient();
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await unavailableClient.GetAsync("/api/v1/dashboard/history")).StatusCode);
	}

	private static DashboardCaptureDto Capture(DateTime date, long value)
	{
		DateTime time = date.Date.AddHours(1);
		return new(date.Date, time, time, DashboardHistoryPolicy.Version,
			DashboardHistoryPolicy.Keys.Select(key => new DashboardKpiValueDto(key, value, "count", "fixture-scope", "fixture-policy", time, [])).ToArray());
	}

	private sealed class RecordingHistory : IDashboardHistory
	{
		public int Reads { get; private set; }
		public int Captures { get; private set; }
		public Task<BackendResult<DashboardHistoryDto>> ReadAsync(int historyDays, CancellationToken cancellationToken)
		{
			Reads++;
			return Task.FromResult(BackendResult<DashboardHistoryDto>.Success(DashboardHistoryPolicy.Build(historyDays, s_now, [])));
		}
		public Task<DashboardCaptureResult> CaptureCurrentDayAsync(CancellationToken cancellationToken)
		{
			Captures++;
			throw new InvalidOperationException("GET must never capture.");
		}
	}
}
