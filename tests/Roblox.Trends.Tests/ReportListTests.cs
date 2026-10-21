using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ReportListTests
{
	private static readonly DateTime s_nowUtc = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

	[Theory]
	[InlineData("pageSize=0")]
	[InlineData("pageSize=101")]
	[InlineData("pageSize=-1")]
	[InlineData("pageSize=abc")]
	[InlineData("cursor=invalid")]
	public async Task InvalidQueryDoesNotReachStorageAsync(string query)
	{
		var reader = new RecordingReader();
		using var factory = CreateFactory(reader);
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/reports?" + query);

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Equal(0, reader.ReadCount);
	}

	[Fact]
	public async Task MissingPersistenceIsUnavailableRatherThanAnEmptyReportHistoryAsync()
	{
		using var factory = new DevelopmentApiFactory();
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/reports");

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		using var payload = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
		Assert.Equal("persistence_not_configured", payload.RootElement.GetProperty("code").GetString());
	}

	[Fact]
	public async Task ReadReturnsWireIdentityWindowRetentionAndOpaqueContinuationWithoutCachingAsync()
	{
		var reader = new RecordingReader();
		using var factory = CreateFactory(reader);
		using var client = factory.CreateClient();
		using var response = await client.GetAsync("/api/v1/reports?pageSize=1");
		var page = Assert.IsType<ReportPageDto>(await response.Content.ReadFromJsonAsync<ReportPageDto>());

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.True(response.Headers.CacheControl!.NoStore);
		Assert.Equal(1, page.PageSize);
		Assert.Equal(s_nowUtc, page.AsOfUtc);
		var report = Assert.Single(page.Items);
		Assert.Equal(reader.SnapshotId, report.SnapshotId);
		Assert.Equal("fixture-v1", report.AlgorithmVersion);
		Assert.Equal(s_nowUtc.AddDays(-7), report.PeriodStartUtc);
		Assert.Equal(s_nowUtc.AddDays(1), report.ExpiresAtUtc);
		Assert.NotNull(page.NextCursor);

		using var next = await client.GetAsync("/api/v1/reports?pageSize=1&cursor=" + page.NextCursor);
		Assert.Equal(HttpStatusCode.OK, next.StatusCode);
		Assert.Equal(2, reader.ReadCount);
		Assert.Equal(report.SnapshotId, reader.LastQuery!.BeforeSnapshotId);
		Assert.Equal(report.CreatedAtUtc, reader.LastQuery.BeforeCreatedAtUtc);
		Assert.Equal(page.AsOfUtc, reader.LastQuery.AsOfUtc);
	}

	[Fact]
	public void CursorRejectsExpiredFutureNonUtcAndUnknownVersionState()
	{
		Assert.True(ReportListQuery.TryCreate(1, null, s_nowUtc, out var query, out _));
		string valid = query!.CreateNextCursor(s_nowUtc.AddMinutes(-1), Guid.NewGuid());
		Assert.True(ReportListQuery.TryCreate(100, valid, s_nowUtc.AddMinutes(5).AddTicks(-1), out _, out _));
		Assert.False(ReportListQuery.TryCreate(1, valid, s_nowUtc.AddMinutes(5), out _, out string? expired));
		Assert.Equal("report_cursor_expired", expired);
		Assert.False(ReportListQuery.TryCreate(1, valid, s_nowUtc.AddTicks(-1), out _, out _));
		Assert.False(ReportListQuery.TryCreate(1, new string('a', 1025), s_nowUtc, out _, out _));
		Assert.False(ReportListQuery.TryCreate(1, string.Empty, s_nowUtc, out _, out _));
		foreach (var state in new[]
		{
			new { Version = 2, AsOfUtc = s_nowUtc, BeforeCreatedAtUtc = s_nowUtc, BeforeSnapshotId = Guid.NewGuid() },
			new { Version = 1, AsOfUtc = s_nowUtc, BeforeCreatedAtUtc = s_nowUtc.AddTicks(1), BeforeSnapshotId = Guid.NewGuid() },
			new { Version = 1, AsOfUtc = DateTime.SpecifyKind(s_nowUtc, DateTimeKind.Unspecified), BeforeCreatedAtUtc = s_nowUtc, BeforeSnapshotId = Guid.NewGuid() },
			new { Version = 1, AsOfUtc = s_nowUtc, BeforeCreatedAtUtc = s_nowUtc, BeforeSnapshotId = Guid.Empty }
		})
		{
			string cursor = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(state)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
			Assert.False(ReportListQuery.TryCreate(1, cursor, s_nowUtc, out _, out _));
		}
	}

	private static WebApplicationFactory<Program> CreateFactory(RecordingReader reader) =>
		new DevelopmentApiFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IReportReader>();
			services.AddSingleton<IReportReader>(reader);
			services.RemoveAll<TimeProvider>();
			services.AddSingleton<TimeProvider>(new FixedClock());
		}));

	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(s_nowUtc);
	}

	private sealed class RecordingReader : IReportReader
	{
		public Guid SnapshotId { get; } = Guid.NewGuid();
		public int ReadCount { get; private set; }
		public ReportListQuery? LastQuery { get; private set; }

		public Task<BackendResult<ReportPageDto>> ReadAsync(ReportListQuery query, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			ReadCount++;
			LastQuery = query;
			var report = new ReportListItemDto(SnapshotId, "fixture-v1", s_nowUtc.AddHours(-1), s_nowUtc.AddDays(-7),
				s_nowUtc.AddHours(-1), s_nowUtc.AddDays(1));
			return Task.FromResult(BackendResult<ReportPageDto>.Success(new([report], query.PageSize, query.AsOfUtc,
				query.CreateNextCursor(report.CreatedAtUtc, report.SnapshotId))));
		}
	}
}
