using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ReportReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly DateTime s_nowUtc = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task KeysetUsesUniqueOrderAndPinnedIngestBoundaryWithoutReadingSnapshotPayloads()
	{
		var clock = new ManualClock(s_nowUtc);
		await using var db = fixture.CreateContext(clock);
		db.AnalysisSnapshots.AddRange(Row(1), Row(2), Row(3));
		var expired = Row(4);
		expired.PersistedAtUtc = s_nowUtc.AddDays(-45);
		expired.ExpiresAtUtc = s_nowUtc;
		db.AnalysisSnapshots.Add(expired);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var reader = new PostgresReportReader(db);

		var first = (await reader.ReadAsync(Query(2), default)).Value!;
		Assert.Equal(new[] { Id(3), Id(2) }, first.Items.Select(row => row.SnapshotId));
		Assert.NotNull(first.NextCursor);
		Assert.Empty(db.ChangeTracker.Entries());

		// A later arrival with an older analysis time must not enter this traversal.
		var laterArrival = Row(5);
		laterArrival.CreatedAtUtc = s_nowUtc.AddHours(-2);
		laterArrival.PersistedAtUtc = s_nowUtc.AddSeconds(1);
		db.AnalysisSnapshots.Add(laterArrival);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		clock.NowUtc = s_nowUtc.AddSeconds(2);
		var second = (await reader.ReadAsync(Query(2, first.NextCursor, clock.NowUtc), default)).Value!;

		Assert.Equal(Id(1), Assert.Single(second.Items).SnapshotId);
		Assert.Equal(s_nowUtc, second.AsOfUtc);
		Assert.Null(second.NextCursor);
		Assert.Equal(0, await db.Jobs.CountAsync());
		Assert.Equal(0, await db.ExportJobs.CountAsync());
	}

	[Fact]
	public async Task RetentionIsRecheckedAtExactCutoffBetweenPagesAndExpiredCursorCannotRead()
	{
		var clock = new ManualClock(s_nowUtc);
		await using var db = fixture.CreateContext(clock);
		var expiring = Row(2);
		expiring.ExpiresAtUtc = s_nowUtc.AddSeconds(2);
		db.AnalysisSnapshots.AddRange(Row(1), expiring, Row(3));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var reader = new PostgresReportReader(db);
		var first = (await reader.ReadAsync(Query(1), default)).Value!;
		var continuation = Query(1, first.NextCursor);
		clock.NowUtc = s_nowUtc.AddSeconds(2);

		var second = (await reader.ReadAsync(continuation, default)).Value!;
		Assert.Equal(Id(1), Assert.Single(second.Items).SnapshotId);
		clock.NowUtc = s_nowUtc.AddMinutes(5);
		var stale = await reader.ReadAsync(continuation, default);
		Assert.Equal(BackendResultKind.Invalid, stale.Kind);
		Assert.Equal("report_cursor_expired", stale.ErrorCode);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(continuation, new CancellationToken(true)));
	}

	[Fact]
	public async Task RealHttpReadUsesRetentionAndDoesNotEnqueueWorkOrDownloadPayloads()
	{
		var clock = new ManualClock(s_nowUtc);
		await using var db = fixture.CreateContext(clock);
		db.AnalysisSnapshots.Add(Row(1));
		await db.SaveChangesAsync();
		using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
		{
			builder.UseEnvironment("Development");
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", fixture.ConnectionString);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			builder.ConfigureServices(services =>
			{
				services.RemoveAll<TimeProvider>();
				services.AddSingleton<TimeProvider>(clock);
			});
		});
		using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
		using var response = await client.GetAsync("/api/v1/reports?pageSize=1");
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var page = Assert.IsType<ReportPageDto>(await response.Content.ReadFromJsonAsync<ReportPageDto>());
		Assert.Equal(Id(1), Assert.Single(page.Items).SnapshotId);
		Assert.Equal(0, await db.Jobs.CountAsync());
		Assert.Equal(0, await db.ExportJobs.CountAsync());
	}

	private static ReportListQuery Query(int pageSize, string? cursor = null, DateTime? nowUtc = null)
	{
		Assert.True(ReportListQuery.TryCreate(pageSize, cursor, nowUtc ?? s_nowUtc, out var query, out _));
		return query!;
	}

	private static Guid Id(int value) => Guid.Parse($"00000000-0000-0000-0000-{value:000000000000}");

	private static AnalysisSnapshotRow Row(int id) => new()
	{
		SnapshotId = Id(id), AlgorithmVersion = "report-fixture-v1", CreatedAtUtc = s_nowUtc.AddHours(-1),
		PeriodStartUtc = s_nowUtc.AddDays(-7), PeriodEndUtc = s_nowUtc.AddHours(-1),
		GamesJson = "{\"deliberatelyNotASnapshotDto\":true}", InputsJson = "{}",
		PersistedAtUtc = s_nowUtc.AddHours(-1), ExpiresAtUtc = s_nowUtc.AddDays(1)
	};

	private sealed class ManualClock(DateTime nowUtc) : TimeProvider
	{
		public DateTime NowUtc { get; set; } = nowUtc;
		public override DateTimeOffset GetUtcNow() => new(NowUtc);
	}
}
