using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;

if (args.Length != 1)
{
	throw new ArgumentException("Pass the absolute fixture-manifest output path.");
}
string connection = Environment.GetEnvironmentVariable("ROBLOX_TRENDS_MIGRATION_CONNECTION")
	?? throw new InvalidOperationException("An explicit disposable migration connection is required.");
NpgsqlConnectionStringBuilder selected = new(connection);
if (selected.Host != "127.0.0.1" || selected.Port != 55879 || selected.Database != "migration_smoke" || selected.Username != "migration")
{
	throw new InvalidOperationException("This fixture tool only accepts the owned 127.0.0.1:55879/migration_smoke profile as migration.");
}
const string fixtureLabel = "[MIGRATION FIXTURE]";
long[] gameIds = [910000001, 910000002, 910000003];
await using TrendsDbContext db = new(new DbContextOptionsBuilder<TrendsDbContext>().UseNpgsql(connection).Options, TimeProvider.System);
if (await db.Games.IgnoreQueryFilters().AnyAsync(row => gameIds.Contains(row.UniverseId) && !row.Name.StartsWith(fixtureLabel)))
{
	throw new InvalidOperationException("Fixture identity collides with unlabelled data; nothing will be overwritten.");
}
DateTime now = DateTime.UtcNow;
now = new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc);
DateTime latest = now.AddMinutes(-2);
PostgresObservationStore observations = new(db);
for (int index = 0; index < gameIds.Length; index++)
{
	long id = gameIds[index];
	List<ObservationDto> facts = [];
	for (int slot = 0; slot <= 60; slot++)
	{
		DateTime observed = latest.AddHours(-6 * slot);
		facts.Add(Point(id, "ccu", 50 + (60 - slot) * 5 + index * 10, "concurrent_players", observed, now));
		facts.Add(Point(id, "visits", 10000 + (60 - slot) * 500 + index * 1000, "count", observed, now));
	}
	IngestionResult saved = await observations.SaveAsync(new GameMetadata(id, id + 100,
		$"{fixtureLabel} Game {index + 1}", $"{fixtureLabel} Creator {index + 1}", now.AddDays(-20),
		$"{fixtureLabel} synthetic local survival and space evidence; no provider collection.", now,
		UpdatedAtUtc: latest, GameUrl: $"https://www.roblox.com/games/{id + 100}", CreatorId: 42 + index,
		CreatorType: "User", MetadataObservedAtUtc: latest,
		MetadataProvenance: "https://example.invalid/migration-fixture/local-only", MetadataQuality: "observed"), facts, default);
	if (saved.ConflictKeys.Count != 0)
	{
		throw new InvalidOperationException("Fixture observations conflicted with existing data.");
	}
}
PostgresJobQueue queue = new(db);
List<Guid> runIds = [];
for (int index = 0; index < 2; index++)
{
	Guid jobId = await queue.EnqueueAsync(new JobRequest(RobloxDiscoveryJobs.JobType, RobloxDiscoveryJobs.Payload, "roblox"), default);
	JobLease lease = await queue.ClaimSpecificAsync(jobId, RobloxDiscoveryJobs.JobType, "roblox", "migration_fixture",
		TimeSpan.FromMinutes(2), default) ?? throw new InvalidOperationException("Could not claim the owned fixture discovery job.");
	DateTime completed = now.AddMinutes(-10 + index);
	long[] top = index == 0 ? [gameIds[0], gameIds[1]] : [gameIds[0], gameIds[2]];
	long[] up = index == 0 ? [gameIds[0]] : [gameIds[2]];
	RobloxDiscoveryRunDto run = new(jobId, "roblox", "roblox-charts-v1.0", "all", "all", completed.AddSeconds(-2), completed,
		"completed", [Chart("top-trending", top, completed), Chart("up-and-coming", up, completed)], top.Union(up).ToArray());
	PostgresRobloxDiscoveryRunStore store = new(db);
	if (!await store.SaveAndCompleteAsync(jobId, lease.LeaseToken, run, default)
		|| await store.ReadAsync(jobId, default) is null)
	{
		throw new InvalidOperationException("Fixture run did not pass the real persisted-run validator.");
	}
	runIds.Add(jobId);
}
string developerKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("migration-fixture-developer-" + now.ToString("O", CultureInfo.InvariantCulture)))).ToLowerInvariant();
await new PostgresDiscoveryCatalog(db).IngestAsync([
	new DiscoveryOrigin(gameIds[1], "roblox_developer", developerKey, latest,
		JsonSerializer.Serialize(new { Fixture = true, Name = $"{fixtureLabel} Game 2", Genre = "Strategy", CreatorId = 42, CreatorType = "User", OwnerVerified = true }),
		SeedUniverseId: gameIds[0], Depth: 0, Position: 1,
		RequestedContextJson: "{\"fixture\":true}", AppliedContextJson: "{\"fixture\":true}")
], now.AddDays(30), default);

Guid contentJob = await queue.EnqueueAsync(new JobRequest("source_collection", "{\"fixture\":true}", "youtube"), default);
JobLease contentLease = await queue.ClaimSpecificAsync(contentJob, "source_collection", "youtube", "migration_fixture",
	TimeSpan.FromMinutes(2), default) ?? throw new InvalidOperationException("Could not claim owned metadata fixture.");
if (!await new PostgresExternalCollectionStore(db).SaveAndCompleteAsync(contentJob, contentLease.LeaseToken, "youtube",
	[new SourceEntity("fixture0001", "video", $"{fixtureLabel} synthetic local video", "https://www.youtube.com/watch?v=fixture0001",
		CreatedAtUtc: now.AddDays(-2), ChannelId: "migration_fixture_channel", MetadataObservedAtUtc: latest,
		MetadataProvenance: "migration-fixture://local-only", Description: $"{fixtureLabel} local-only synthetic description",
		Tags: ["migration-fixture", "not-real-provider-data"], DurationSeconds: 123, MetadataQuality: "observed",
		ContentMetadataObservedAtUtc: latest, ContentMetadataProvenance: "migration-fixture://local-only")], [], default))
{
	throw new InvalidOperationException("Could not persist fixture content through the real storage boundary.");
}
Guid contentId = await db.ExternalEntities.Where(row => row.SourceId == "youtube" && row.ExternalEntityId == "fixture0001")
	.Select(row => row.Id).SingleAsync();
var fixtureClock = TimeProvider.System;
var fixtureMonitoring = new PostgresCandidateMonitoring(db, queue, fixtureClock,
	new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
DashboardCaptureResult dailyCapture = await new PostgresDashboardHistory(db, new PostgresDiscoveryCatalog(db),
	fixtureMonitoring, fixtureClock).CaptureCurrentDayAsync(default);
string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
{
	Fixture = true,
	Label = fixtureLabel,
	Profile = "127.0.0.1:55879/migration_smoke",
	SeededAtUtc = now,
	GameIds = gameIds,
	RunIds = runIds,
	ContentId = contentId,
	ObservationCount = gameIds.Length * 61 * 2,
	DailyCaptureStatus = dailyCapture.Status,
	ProvidersCalled = false
}, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
Console.WriteLine("Seeded labelled disposable fixtures through real observation/discovery/content stores; no providers called.");

static ObservationDto Point(long id, string metric, decimal value, string unit, DateTime observed, DateTime collected) =>
	new("roblox", id.ToString(CultureInfo.InvariantCulture), "game", metric, value, unit, observed, observed, observed, collected,
		null, null, "observed", "https://example.invalid/migration-fixture/local-only", "migration-fixture-v1");

static RobloxDiscoveryChartDto Chart(string sort, long[] ids, DateTime fetched) => new(sort, sort, "available",
	"returned_slice_no_pagination", null, "device=all,country=all", fetched,
	"https://apis.roblox.com/explore-api/v1/get-sort-content", 1, null, false,
	ids.Select((id, index) => new RobloxDiscoveryGameDto(id, id + 100, index + 1,
		$"[MIGRATION FIXTURE] Game {id - 910000000}", 100 + index, 10, 0, "Strategy", false, "Strategy Fixture")).ToArray());
