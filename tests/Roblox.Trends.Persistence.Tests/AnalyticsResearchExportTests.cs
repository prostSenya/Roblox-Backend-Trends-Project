using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Roblox.Trends.Tools.AnalyticsResearchExport;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class AnalyticsResearchExportTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CensusIncludesAllRetainedSourcesAcrossPagesAndPinsConcurrentChanges()
    {
        DateTime persisted = DateTime.UtcNow.AddMinutes(-1);
        await using var db = fixture.CreateContext();
        for (long id = 1; id <= 103; id++) db.Games.Add(Game(id, persisted));
        db.Games.Add(Game(107, persisted.AddDays(-2), persisted.AddDays(-1)));
        db.Games.Add(Game(108, DateTime.UtcNow.AddDays(1)));
        await db.SaveChangesAsync();
        await new PostgresDiscoveryCatalog(db).IngestAsync([
            new(1, "roblox_search", new string('a', 64), persisted, "{\"Name\":\"duplicate origin\"}"),
            new(104, "roblox_search", new string('b', 64), persisted, "{\"Name\":\"metadata missing\",\"Genre\":\"Fixture\"}")],
            DateTime.UtcNow.AddDays(1), default);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO roblox_chart_tracking_snapshots(id,universe_id,last_top_seen_at_utc,first_tracked_at_utc,persisted_at_utc,expires_at_utc)
            VALUES ({Guid.NewGuid()},105,{persisted},{persisted},{persisted},{persisted.AddDays(1)})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO universe_scan_candidates(universe_id,status,reason,policy_version,first_observed_at_utc,next_evaluation_at_utc,persisted_at_utc,expires_at_utc)
            VALUES(106,'excluded','fixture','fixture',{persisted},{persisted.AddDays(1)},{persisted},{persisted.AddDays(1)})
            """);
        DateTime asOf = DateTime.UtcNow;
        var rows = new List<ResearchCatalogGame>();
        var summary = await new PostgresAnalyticsResearchReader(db).ReadAsync(asOf, TimeSpan.FromMinutes(15), async (game, token) =>
        {
            rows.Add(game);
            if (game.UniverseId == 1)
            {
                await using var concurrent = fixture.CreateContext();
                concurrent.Games.Add(Game(200, persisted));
                await concurrent.SaveChangesAsync(token);
            }
        }, default);
        Assert.Equal(106, summary.Games);
        Assert.Equal(2, summary.Pages);
        Assert.Equal(Enumerable.Range(1, 106).Select(id => (long)id), rows.Select(game => game.UniverseId));
        Assert.Equal(new[] { "discovery_origin", "game_metadata" }, rows[0].CensusSources);
        Assert.Null(rows.Single(game => game.UniverseId == 104).CreatorId);
        Assert.Equal("metadata missing", rows.Single(game => game.UniverseId == 104).Name);
        Assert.Equal("chart_tracking", Assert.Single(rows.Single(game => game.UniverseId == 105).CensusSources));
        Assert.Equal("universe_scan_candidate", Assert.Single(rows.Single(game => game.UniverseId == 106).CensusSources));
        Assert.All(rows, game => Assert.Equal("undetermined", game.Qualification));
        Assert.Equal(JsonValueKind.Array, summary.CatalogPlan.ValueKind);
        Assert.Equal(0, await db.Jobs.CountAsync());
    }

    [Fact]
    public async Task CsvExportUsesExistingWeightedMathRaw14dAndExplicitThematicProvenance()
    {
        DateTime now = DateTime.UtcNow.AddSeconds(-1);
        now = new DateTime(now.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        await using var db = fixture.CreateContext();
        var game = Game(1, now.AddDays(-15));
        game.Name = "=Snow \"Cleaning\"\nWinter";
        game.Description = "Christmas research fixture";
        db.Games.Add(game);
        db.Games.Add(Game(2, now.AddDays(-1)));
        for (int day = 0; day <= 14; day++)
            db.GameObservations.Add(Observation(1, now.AddDays(-14 + day), day == 14 ? 10000 : 2000, now.AddMinutes(-1)));
        db.GameObservations.Add(Observation(1, now.AddHours(-6), 10000, now.AddMinutes(-1)));
        db.GameObservations.Add(Observation(1, now.AddDays(-14).AddHours(-1), 2000, now.AddMinutes(-1)));
        await db.SaveChangesAsync();
        string parent = Path.Combine(Path.GetTempPath(), "trends-research-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        string target = Path.Combine(parent, "export");
        try
        {
            var profile = new TemporalCadenceProfile("fixture-coarse-not-calibrated", TimeSpan.FromDays(1), 1m, 4, 1m);
            var summary = await ResearchExportWriter.ExportAsync(new PostgresAnalyticsResearchReader(db), now, profile, target, default);
            Assert.Equal(2, summary.Games);
            var fixtureGame = new ResearchCatalogGame(1, null, "fixture", null, null, null, null, null, null, null,
                now, now, null, "undetermined", "missing_retained_snapshot", null, null, null, [], [], []);
            Assert.Equal(ResearchExportWriter.Headers().Count(), ResearchExportWriter.Values(fixtureGame, now, profile).Count());
            string csv = await File.ReadAllTextAsync(Path.Combine(target, "games-analytics.csv"));
            Assert.Contains("MeanCcu24h", csv);
            Assert.Contains("\"4000\"", csv);
            Assert.Contains("\"'=" + "Snow \"\"Cleaning\"\"\nWinter\"", csv);
            var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(target, "metadata.json")));
            Assert.False(metadata.RootElement.GetProperty("Calibrated").GetBoolean());
            Assert.Equal(16, metadata.RootElement.GetProperty("ThematicRows").GetInt64());
            string raw = await File.ReadAllTextAsync(Path.Combine(target, "cleaning-christmas-history.csv"));
            Assert.StartsWith("UniverseId,GameName,ObservedAtUtc", raw);
            Assert.Contains("Snow \"\"Cleaning\"\"\nWinter", raw);
            Assert.Contains("keyword_heuristic:clean", raw);
            Assert.Contains("cleaning;christmas;winter", raw);
            Assert.DoesNotContain(now.AddDays(-14).AddHours(-1).ToString("O", CultureInfo.InvariantCulture), raw);
            Assert.Equal(3, Directory.GetFiles(target).Length);
            Assert.Empty(Directory.GetDirectories(parent, ".analytics-research-*"));
            await Assert.ThrowsAsync<IOException>(() => ResearchExportWriter.ExportAsync(new PostgresAnalyticsResearchReader(db), now, profile, target, default));
            var captured = new List<ResearchCatalogGame>();
            var offlineSummary = await new PostgresAnalyticsResearchReader(db).ReadAsync(now, profile.MaximumCarry,
                (row, _) => { captured.Add(row); return Task.CompletedTask; }, default);
            string offlineFile = Path.Combine(parent, "source.jsonl");
            await File.WriteAllLinesAsync(offlineFile, new[] { JsonSerializer.Serialize(offlineSummary) }
                .Concat(captured.Select(row => JsonSerializer.Serialize(row))));
            string compressed = offlineFile + ".gz";
            await using (var compressedFile = File.Create(compressed))
            await using (var gzip = new GZipStream(compressedFile, CompressionMode.Compress))
            await using (var plain = File.OpenRead(offlineFile))
                await plain.CopyToAsync(gzip);
            string offlineTarget = Path.Combine(parent, "offline");
            await ResearchExportWriter.ExportAsync((consume, token) => OfflineResearchSource.ReadAsync(compressed, now,
                profile.MaximumCarry, consume, token), now, profile, offlineTarget, default);
            Assert.Equal(csv, await File.ReadAllTextAsync(Path.Combine(offlineTarget, "games-analytics.csv")));
            Assert.Equal(raw, await File.ReadAllTextAsync(Path.Combine(offlineTarget, "cleaning-christmas-history.csv")));
            await File.WriteAllLinesAsync(offlineFile, new[] { JsonSerializer.Serialize(offlineSummary), JsonSerializer.Serialize(captured[0]) });
            string brokenTarget = Path.Combine(parent, "incomplete");
            await Assert.ThrowsAsync<InvalidDataException>(() => ResearchExportWriter.ExportAsync((consume, token) =>
                OfflineResearchSource.ReadAsync(offlineFile, now, profile.MaximumCarry, consume, token), now, profile, brokenTarget, default));
            Assert.False(Directory.Exists(brokenTarget));
        }
        finally { Directory.Delete(parent, recursive: true); }
    }

    [Fact]
    public async Task CancellationDoesNotPublishPartialDirectory()
    {
        await using var db = fixture.CreateContext();
        string parent = Path.Combine(Path.GetTempPath(), "trends-research-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        string target = Path.Combine(parent, "cancelled");
        try
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ResearchExportWriter.ExportAsync(new PostgresAnalyticsResearchReader(db), DateTime.UtcNow,
                new("fixture", TimeSpan.FromMinutes(15), .85m, 4, .85m), target, cancellation.Token));
            Assert.False(Directory.Exists(target));
            Assert.Empty(Directory.GetDirectories(parent));
        }
        finally { Directory.Delete(parent, recursive: true); }
    }

    [Fact]
    public void CsvEscapesFormulasQuotesAndNewlinesButKeepsNumericNegativeMetrics()
    {
        Assert.Equal("\"' =1+1\"", ResearchExportWriter.CsvCell(" =1+1"));
        Assert.Equal("\"-25.5\"", ResearchExportWriter.CsvCell("-25.5"));
        Assert.Equal("\"a,\"\"b\"\"\nc\"", ResearchExportWriter.CsvCell("a,\"b\"\nc"));
        Assert.Equal("\"\"", ResearchExportWriter.CsvCell(null));
    }

    [Fact]
    public async Task PerGameCapacityFailureNeverPublishesPartialCatalog()
    {
        DateTime now = DateTime.UtcNow.AddSeconds(-1);
        await using var db = fixture.CreateContext();
        db.Games.Add(Game(1, now.AddDays(-1)));
        await db.SaveChangesAsync();
        await using (var seed = await db.Database.BeginTransactionAsync())
        {
            // Isolated test fixture only: avoid telemetry trigger cost during bulk setup.
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE game_observations DISABLE TRIGGER monitoring_observation_events");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO game_observations
                (id,universe_id,semantic_key,payload_hash,source_id,external_entity_id,entity_kind,metric_key,value,unit_scale,
                    window_start_utc,window_end_utc,observed_at_utc,collected_at_utc,data_quality,provenance,adapter_version,persisted_at_utc,expires_at_utc)
                SELECT gen_random_uuid(),1,md5(i::text),md5(i::text),'roblox','1','game','ccu',10,'concurrent_players',
                    at,at,at,at,'observed','fixture','test',statement_timestamp()-interval '1 minute',statement_timestamp()+interval '1 day'
                FROM generate_series(1,50001) i CROSS JOIN LATERAL (SELECT statement_timestamp()-i*interval '1 second' AS at) sample
                """);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE game_observations ENABLE TRIGGER monitoring_observation_events");
            await seed.CommitAsync();
        }
        string parent = Path.Combine(Path.GetTempPath(), "trends-research-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        string target = Path.Combine(parent, "capacity");
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => ResearchExportWriter.ExportAsync(new PostgresAnalyticsResearchReader(db),
                DateTime.UtcNow, new("fixture", TimeSpan.FromMinutes(15), .85m, 4, .85m), target, default));
            Assert.False(Directory.Exists(target));
            Assert.Empty(Directory.GetDirectories(parent));
            Assert.Equal(50001, await db.GameObservations.CountAsync());
        }
        finally { Directory.Delete(parent, recursive: true); }
    }

    [Theory]
    [InlineData("future_ccu")]
    [InlineData("future_visits")]
    [InlineData("non_utc_latest")]
    [InlineData("visibility_before_asof")]
    [InlineData("latest_mismatch")]
    [InlineData("non_utc_metadata")]
    public async Task OfflineRejectsMalformedLatestLineageAndVisibilityBeforePublication(string invalid)
    {
        DateTime now = DateTime.UtcNow.AddSeconds(-1);
        using var empty = JsonDocument.Parse("[]");
        var summary = new ResearchReadSummary("analytics-research-export-v1", "fixture-read-only", now,
            invalid == "visibility_before_asof" ? now.AddSeconds(-1) : now.AddSeconds(1), now.AddDays(-14),
            now.AddDays(-14).AddMinutes(-15), 1, 1, invalid == "latest_mismatch" ? 1 : 0,
            empty.RootElement.Clone(), empty.RootElement.Clone());
        var game = new ResearchCatalogGame(1, null, "fixture", null, null, null, null, null, null, null,
            now, now, null, "undetermined", "missing_retained_snapshot", null, null, null, [], [], []);
        game = invalid switch
        {
            "future_ccu" => game with { LastCcuObservedAtUtc = now.AddHours(1) },
            "future_visits" => game with { LastVisitsObservedAtUtc = now.AddHours(1) },
            "non_utc_latest" => game with { LastCcuObservedAtUtc = DateTime.SpecifyKind(now, DateTimeKind.Unspecified) },
            "latest_mismatch" => game with { LastCcuObservedAtUtc = now.AddHours(-1), Observations = [
                new(Guid.NewGuid(), 1, now.AddMinutes(-5), "ccu", 1, "concurrent_players", "observed", now.AddMinutes(-5), "fixture")] },
            "non_utc_metadata" => game with { CreatedAtUtc = DateTime.SpecifyKind(now, DateTimeKind.Unspecified) },
            _ => game
        };
        string parent = Path.Combine(Path.GetTempPath(), "trends-research-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        string input = Path.Combine(parent, "source.jsonl");
        string output = Path.Combine(parent, "rejected");
        try
        {
            await File.WriteAllLinesAsync(input, [JsonSerializer.Serialize(summary), JsonSerializer.Serialize(game)]);
            await Assert.ThrowsAsync<InvalidDataException>(() => ResearchExportWriter.ExportAsync((consume, token) =>
                OfflineResearchSource.ReadAsync(input, now, TimeSpan.FromMinutes(15), consume, token), now,
                new("fixture", TimeSpan.FromMinutes(15), .85m, 4, .85m), output, default));
            Assert.False(Directory.Exists(output));
            Assert.Empty(Directory.GetDirectories(parent));
        }
        finally { Directory.Delete(parent, recursive: true); }
    }

    private static GameRow Game(long id, DateTime persisted, DateTime? expires = null) => new()
    {
        UniverseId = id, Name = "Game " + id, DeveloperName = "fixture", FirstSeenAtUtc = persisted,
        PersistedAtUtc = persisted, ExpiresAtUtc = expires ?? persisted.AddDays(30)
    };

    private static GameObservationRow Observation(long id, DateTime at, decimal value, DateTime persisted) => new()
    {
        Id = Guid.NewGuid(), UniverseId = id, SourceId = "roblox", EntityKind = "game", ExternalEntityId = id.ToString(CultureInfo.InvariantCulture),
        SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"), MetricKey = "ccu", Value = value,
        UnitScale = "concurrent_players", WindowStartUtc = at, WindowEndUtc = at, ObservedAtUtc = at, CollectedAtUtc = at,
        DataQuality = "observed", Provenance = "fixture", AdapterVersion = "test", PersistedAtUtc = persisted, ExpiresAtUtc = persisted.AddDays(1)
    };
}
