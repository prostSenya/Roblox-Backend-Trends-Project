using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Xunit;

namespace Roblox.Trends.Export.Tests;

public sealed class GoogleDriveRetryAfterTests
{
	private static readonly DateTimeOffset s_now = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);
	private static readonly IOptions<GoogleDriveOptions> s_options = Options.Create(new GoogleDriveOptions { AccessToken = "fixture-token" });

	[Theory]
	[InlineData("generate", 429, false)]
	[InlineData("generate", 429, true)]
	[InlineData("generate", 503, false)]
	[InlineData("generate", 503, true)]
	[InlineData("upload", 429, false)]
	[InlineData("upload", 503, true)]
	[InlineData("conflict_read", 429, false)]
	[InlineData("conflict_read", 503, true)]
	public async Task ProviderDeadlineIsPreservedAcrossEveryDriveRequest(string operation, int status, bool date)
	{
		string header = date ? s_now.AddMinutes(2).ToString("R", CultureInfo.InvariantCulture) : "120";
		using var transport = new DriveResponse((HttpStatusCode)status, [header], operation == "conflict_read");
		using var http = new HttpClient(transport);
		var client = new GoogleDriveClient(http, s_options, new FixedClock());

		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => operation == "generate"
			? client.GenerateFileIdAsync(default)
			: client.UploadAsync("checkpoint_file", new ExportFile("fixture.json", "application/json", [123, 125]), default));

		Assert.Equal(status == 429 ? "google_drive_rate_limited" : "google_drive_unavailable", error.Code);
		Assert.True(error.Retryable);
		Assert.Equal(s_now.AddMinutes(2).UtcDateTime, error.RetryNotBeforeUtc);
		Assert.Equal(operation == "conflict_read" ? 2 : 1, transport.Calls);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("not-a-delay")]
	[InlineData("-1")]
	[InlineData("1.5")]
	[InlineData("120, 180")]
	public async Task MissingOrMalformedHeaderUsesNormalWorkerBackoff(string? header)
	{
		using var transport = new DriveResponse(HttpStatusCode.TooManyRequests, header is null ? [] : [header]);
		using var http = new HttpClient(transport);
		var client = new GoogleDriveClient(http, s_options, new FixedClock());
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => client.GenerateFileIdAsync(default));
		Assert.True(error.Retryable);
		Assert.Null(error.RetryNotBeforeUtc);
		Assert.Equal(1, transport.Calls);
	}

	[Fact]
	public async Task ConflictingDuplicateHeadersUseNormalWorkerBackoff()
	{
		using var transport = new DriveResponse(HttpStatusCode.ServiceUnavailable, ["120", "180"]);
		using var http = new HttpClient(transport);
		var client = new GoogleDriveClient(http, s_options, new FixedClock());
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() => client.GenerateFileIdAsync(default));
		Assert.Null(error.RetryNotBeforeUtc);
	}

	[Theory]
	[InlineData("0")]
	[InlineData("Wed, 21 Oct 2026 11:59:59 GMT")]
	public async Task ElapsedDeadlineDoesNotBecomeANegativeDelay(string header)
	{
		using var transport = new DriveResponse(HttpStatusCode.ServiceUnavailable, [header]);
		using var http = new HttpClient(transport);
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new GoogleDriveClient(http, s_options, new FixedClock()).GenerateFileIdAsync(default));
		Assert.Equal(s_now.UtcDateTime, error.RetryNotBeforeUtc);
	}

	[Theory]
	[InlineData("172800")]
	[InlineData("Fri, 23 Oct 2026 12:00:00 GMT")]
	[InlineData("9999999999999999999999999999999999999999999")]
	public async Task OversizedCooldownIsNotShortenedToTheWorkerBudget(string header)
	{
		using var transport = new DriveResponse(HttpStatusCode.TooManyRequests, [header]);
		using var http = new HttpClient(transport);
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new GoogleDriveClient(http, s_options, new FixedClock()).GenerateFileIdAsync(default));
		Assert.True(error.RetryNotBeforeUtc > s_now.AddDays(1).UtcDateTime);
		Assert.Equal(DateTimeKind.Utc, error.RetryNotBeforeUtc!.Value.Kind);
	}

	[Theory]
	[InlineData(401, "google_drive_unauthorized")]
	[InlineData(403, "google_drive_forbidden")]
	[InlineData(400, "google_drive_request_rejected")]
	public async Task PermanentFailuresDoNotBecomeRetryableBecauseOfAHeader(int status, string code)
	{
		using var transport = new DriveResponse((HttpStatusCode)status, ["120"]);
		using var http = new HttpClient(transport);
		JobExecutionException error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new GoogleDriveClient(http, s_options, new FixedClock()).GenerateFileIdAsync(default));
		Assert.Equal(code, error.Code);
		Assert.False(error.Retryable);
		Assert.Null(error.RetryNotBeforeUtc);
	}

	[Fact]
	public async Task TraceHttpLoggingDoesNotExposeTheAuthorizationToken()
	{
		const string Token = "fixture-secret-that-must-never-appear-in-http-logs";
		var logs = new RecordedLogs();
		var services = new ServiceCollection();
		services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
		services.AddTrendsGoogleDrive(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["GoogleDrive:AccessToken"] = Token
		}).Build());
		services.AddHttpClient<GoogleDriveClient>().ConfigurePrimaryHttpMessageHandler(() => new AuthorizedReply(Token));
		await using ServiceProvider provider = services.BuildServiceProvider();
		Assert.Equal("fixture_file", await provider.GetRequiredService<GoogleDriveClient>().GenerateFileIdAsync(default));
		Assert.NotEmpty(logs.Messages);
		Assert.Contains(logs.Messages, message => message.Contains("Authorization", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(logs.Messages, message => message.Contains(Token, StringComparison.Ordinal));
	}

	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => s_now;
	}

	private sealed class DriveResponse(HttpStatusCode status, string[] headers, bool conflictFirst = false) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Calls++;
			var response = new HttpResponseMessage(conflictFirst && Calls == 1 ? HttpStatusCode.Conflict : status);
			response.Headers.TryAddWithoutValidation("Retry-After", headers);
			return Task.FromResult(response);
		}
	}

	private sealed class AuthorizedReply(string expectedToken) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Assert.Equal(expectedToken, request.Headers.Authorization?.Parameter);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ids\":[\"fixture_file\"]}") });
		}
	}

	private sealed class RecordedLogs : ILoggerProvider, ILogger
	{
		public List<string> Messages { get; } = [];
		public ILogger CreateLogger(string categoryName) => this;
		public void Dispose() { }
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
		public bool IsEnabled(LogLevel logLevel) => true;
		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Messages.Add(formatter(state, exception));
	}
}
