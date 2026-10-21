using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Tests;

internal sealed class RemoteApiFixture : WebApplicationFactory<Program>
{
	// Public, deterministic test-only credentials. These never provision an external account/server.
	public static readonly string FirstToken = new('A', 43);
	public static readonly string SecondToken = new('B', 43);
	public static readonly string ControlToken = new('C', 32);
	private readonly bool _persistence;
	private readonly IReadOnlyDictionary<string, string> _overrides;

	public RemoteApiFixture(bool persistence = false, IReadOnlyDictionary<string, string>? overrides = null)
	{
		_persistence = persistence;
		_overrides = overrides ?? new Dictionary<string, string>();
	}

	public TestClock Clock { get; } = new();
	public RecordingScheduler Scheduler { get; } = new();
	public ConcurrentQueue<string> Logs { get; } = new();

	public HttpClient AuthenticatedClient(string? token = null, string origin = "https://localhost")
	{
		HttpClient client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new(origin), AllowAutoRedirect = false });
		client.DefaultRequestHeaders.Authorization = new("Bearer", token ?? FirstToken);
		return client;
	}

	protected override void ConfigureWebHost(IWebHostBuilder builder)
	{
		builder.UseEnvironment("Development");
		var settings = new Dictionary<string, string>
		{
			["RobloxTrends:LocalDesktop"] = "false", ["RemoteAccess:AuthEnabled"] = "true",
			["ConnectionStrings:Trends"] = _persistence ? "Host=127.0.0.1;Port=1;Database=synthetic;Username=synthetic;Timeout=1" : string.Empty,
			["ConnectionStrings:Redis"] = string.Empty, ["Sources:YouTube:ApiKey"] = string.Empty,
			["SchedulerControl:WriteToken"] = ControlToken
		};
		AddCredential(settings, 0, FirstToken, "researcher_one", "Researcher One", false);
		AddCredential(settings, 1, SecondToken, "researcher_two", "Researcher Two", true);
		foreach (var pair in _overrides)
		{
			settings[pair.Key] = pair.Value;
		}
		foreach (var pair in settings)
		{
			builder.UseSetting(pair.Key, pair.Value);
		}
		builder.ConfigureLogging(logging => { logging.ClearProviders(); logging.AddProvider(new RecordingLogs(Logs)); });
		builder.ConfigureServices(services =>
		{
			services.RemoveAll<TimeProvider>();
			services.AddSingleton<TimeProvider>(Clock);
			if (_persistence)
			{
				services.RemoveAll<ISchedulerControlStore>();
				services.AddSingleton<ISchedulerControlStore>(Scheduler);
			}
		});
	}

	private static void AddCredential(Dictionary<string, string> settings, int index, string token, string subject, string name, bool admin)
	{
		string prefix = $"RemoteAccess:Credentials:{index}:";
		settings[prefix + "Subject"] = subject;
		settings[prefix + "DisplayName"] = name;
		settings[prefix + "TokenSha256"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
		settings[prefix + "ExpiresAtUtc"] = new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);
		settings[prefix + "Permissions:0"] = "research.read";
		settings[prefix + "Permissions:1"] = "research.write";
		if (admin)
		{
			settings[prefix + "Permissions:2"] = "scheduler.control";
		}
	}

	internal sealed class TestClock : TimeProvider
	{
		public DateTime NowUtc { get; set; } = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);
		public override DateTimeOffset GetUtcNow() => new(NowUtc);
	}

	internal sealed class RecordingScheduler : ISchedulerControlStore
	{
		public int Writes { get; private set; }
		public Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(new SchedulerControlState(false, false, false, false, 7, DateTime.UnixEpoch));
		public Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update, CancellationToken cancellationToken)
		{
			Writes++;
			return Task.FromResult<SchedulerControlState?>(update.ExpectedRevision == 7 ? new(false, false, false, false, 8, DateTime.UnixEpoch) : null);
		}
	}

	private sealed class RecordingLogs(ConcurrentQueue<string> messages) : ILoggerProvider
	{
		public ILogger CreateLogger(string categoryName) => new RecordingLogger(messages);
		public void Dispose() { }
	}

	private sealed class RecordingLogger(ConcurrentQueue<string> messages) : ILogger
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
		public bool IsEnabled(LogLevel logLevel) => true;
		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception));
	}
}
