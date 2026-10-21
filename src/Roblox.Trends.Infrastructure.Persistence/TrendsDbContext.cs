using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class TrendsDbContext(DbContextOptions<TrendsDbContext> options, TimeProvider timeProvider) : DbContext(options)
{
	public DateTime RetentionNowUtc => timeProvider.GetUtcNow().UtcDateTime;
	public DbSet<GameRow> Games => Set<GameRow>();
	public DbSet<GameObservationRow> GameObservations => Set<GameObservationRow>();
	public DbSet<ExternalEntityRow> ExternalEntities => Set<ExternalEntityRow>();
	public DbSet<ExternalObservationRow> ExternalObservations => Set<ExternalObservationRow>();
	public DbSet<ClassificationRow> Classifications => Set<ClassificationRow>();
	public DbSet<AnalysisSnapshotRow> AnalysisSnapshots => Set<AnalysisSnapshotRow>();
	public DbSet<SnapshotResultRow> SnapshotRows => Set<SnapshotResultRow>();
	public DbSet<JobRow> Jobs => Set<JobRow>();
	public DbSet<ExportJobRow> ExportJobs => Set<ExportJobRow>();
	public DbSet<NoteRow> Notes => Set<NoteRow>();
	public DbSet<SearchImportRow> SearchImports => Set<SearchImportRow>();
	public DbSet<RobloxDiscoveryRunRow> RobloxDiscoveryRuns => Set<RobloxDiscoveryRunRow>();
	public DbSet<DashboardCaptureRow> DashboardCaptures => Set<DashboardCaptureRow>();
    public DbSet<TrendLifecycleCaptureRow> TrendLifecycleCaptures => Set<TrendLifecycleCaptureRow>();

	public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => SaveChangesAsync(true, cancellationToken);

	public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
	{
		PrepareRetention();
		if (ChangeTracker.Entries<SearchImportRow>().Any(entry => entry.State == EntityState.Modified)
			|| ChangeTracker.Entries<RobloxDiscoveryRunRow>().Any(entry => entry.State == EntityState.Modified)
			|| ChangeTracker.Entries<DashboardCaptureRow>().Any(entry => entry.State == EntityState.Modified)
            || ChangeTracker.Entries<TrendLifecycleCaptureRow>().Any(entry => entry.State == EntityState.Modified))
		{
			throw new InvalidOperationException("Search imports, discovery runs and daily captures are immutable.");
		}
		foreach (var entry in ChangeTracker.Entries<SnapshotResultRow>().Where(entry => entry.State == EntityState.Added))
		{
			var parent = AnalysisSnapshots.Local.FirstOrDefault(row => row.SnapshotId == entry.Entity.SnapshotId)
				?? await AnalysisSnapshots.IgnoreQueryFilters().SingleAsync(row => row.SnapshotId == entry.Entity.SnapshotId, cancellationToken);
			entry.Entity.ExpiresAtUtc = new[] { entry.Entity.ExpiresAtUtc, parent.ExpiresAtUtc }.Min();
		}

		foreach (var entry in ChangeTracker.Entries<ExportJobRow>().Where(entry => entry.State == EntityState.Added))
		{
			var parent = Jobs.Local.FirstOrDefault(row => row.JobId == entry.Entity.JobId)
				?? await Jobs.IgnoreQueryFilters().SingleAsync(row => row.JobId == entry.Entity.JobId, cancellationToken);
			entry.Entity.ExpiresAtUtc = new[] { entry.Entity.ExpiresAtUtc, parent.ExpiresAtUtc }.Min();
		}

		return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
	}

	public override int SaveChanges(bool acceptAllChangesOnSuccess)
	{
		throw new NotSupportedException("Use SaveChangesAsync so retention and owned-row expiry are validated.");
	}

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		modelBuilder.Ignore<RetainedRow>();
		modelBuilder.Ignore<ObservationRow>();
		Configure(modelBuilder.Entity<GameRow>(), "games").HasKey(row => row.UniverseId);
		ConfigureObservation(Configure(modelBuilder.Entity<GameObservationRow>(), "game_observations"));
		ConfigureObservation(Configure(modelBuilder.Entity<ExternalObservationRow>(), "external_observations"));
		Configure(modelBuilder.Entity<ExternalEntityRow>(), "external_entities").HasKey(row => row.Id);
		Configure(modelBuilder.Entity<ClassificationRow>(), "classifications").HasKey(row => row.Id);
		Configure(modelBuilder.Entity<AnalysisSnapshotRow>(), "analysis_snapshots").HasKey(row => row.SnapshotId);
		modelBuilder.Entity<AnalysisSnapshotRow>().HasIndex(row => new { row.CreatedAtUtc, row.SnapshotId })
			.HasDatabaseName("ix_analysis_snapshots_created_at_utc_snapshot_id");
		Configure(modelBuilder.Entity<SnapshotResultRow>(), "snapshot_rows").HasKey(row => row.Id);
		Configure(modelBuilder.Entity<JobRow>(), "jobs").HasKey(row => row.JobId);
		Configure(modelBuilder.Entity<ExportJobRow>(), "export_jobs").HasKey(row => row.JobId);
		Configure(modelBuilder.Entity<NoteRow>(), "notes").HasKey(row => row.Id);
		Configure(modelBuilder.Entity<SearchImportRow>(), "search_imports").HasKey(row => row.Id);
		Configure(modelBuilder.Entity<RobloxDiscoveryRunRow>(), "roblox_discovery_runs").HasKey(row => row.Id);
		Configure(modelBuilder.Entity<DashboardCaptureRow>(), "dashboard_captures")
			.HasKey(row => new { row.PolicyVersion, row.DayUtc });
		modelBuilder.Entity<DashboardCaptureRow>().Property(row => row.PolicyVersion).HasMaxLength(128);
		modelBuilder.Entity<DashboardCaptureRow>().Property(row => row.ContentJson).HasColumnType("jsonb");
		modelBuilder.Entity<DashboardCaptureRow>().HasIndex(row => row.DayUtc);
		modelBuilder.Entity<DashboardCaptureRow>().ToTable("dashboard_captures", table =>
			table.HasCheckConstraint("ck_dashboard_captures_bounds", """
				(date_trunc('day', day_utc AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') = day_utc
				AND started_at_utc >= day_utc + interval '5 minutes'
				AND completed_at_utc >= started_at_utc AND completed_at_utc < day_utc + interval '24 hours'
				AND octet_length(content_json::text) <= 32768
				"""));
        Configure(modelBuilder.Entity<TrendLifecycleCaptureRow>(), "trend_lifecycle_captures").HasKey(row => row.Id)
            .HasName("trend_lifecycle_captures_pkey");
        modelBuilder.Entity<TrendLifecycleCaptureRow>().Property(row => row.ContentJson).HasColumnType("jsonb");
        modelBuilder.Entity<TrendLifecycleCaptureRow>().Property(row => row.LabelType).HasMaxLength(16);
        modelBuilder.Entity<TrendLifecycleCaptureRow>().Property(row => row.Metric).HasMaxLength(16);
        modelBuilder.Entity<TrendLifecycleCaptureRow>().Property(row => row.PolicyVersion).HasMaxLength(128);
        modelBuilder.Entity<TrendLifecycleCaptureRow>().HasIndex(row => new { row.DayUtc, row.LabelType, row.Metric, row.Days })
            .IsUnique().HasDatabaseName("ux_trend_lifecycle_capture_day");
        modelBuilder.Entity<TrendLifecycleCaptureRow>().HasIndex(row => row.ExpiresAtUtc)
            .HasDatabaseName("ix_trend_lifecycle_capture_expiry");
        modelBuilder.Entity<TrendLifecycleCaptureRow>().ToTable("trend_lifecycle_captures", table =>
            table.HasCheckConstraint("ck_trend_lifecycle_captures_bounds", """
                label_type IN ('mechanic', 'theme')
                AND metric IN ('visits', 'ccu')
                AND days IN (1, 3, 7)
                AND (date_trunc('day', day_utc AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') = day_utc
                AND sampled_at_utc >= day_utc
                AND sampled_at_utc < day_utc + interval '24 hours'
                AND octet_length(content_json::text) <= 1048576
                """));
		modelBuilder.Entity<RobloxDiscoveryRunRow>().Property(row => row.Status).HasMaxLength(32);
		modelBuilder.Entity<RobloxDiscoveryRunRow>().Property(row => row.ContentJson).HasColumnType("jsonb");
		modelBuilder.Entity<RobloxDiscoveryRunRow>().HasIndex(row => new { row.CompletedAtUtc, row.Id });
		modelBuilder.Entity<RobloxDiscoveryRunRow>().ToTable("roblox_discovery_runs", table =>
		{
			table.HasCheckConstraint("ck_roblox_discovery_runs_bounds", "unique_game_count BETWEEN 0 AND 2000 AND octet_length(content_json::text) <= 20971520 AND started_at_utc <= completed_at_utc");
			table.HasCheckConstraint("ck_roblox_discovery_runs_status", "status IN ('completed', 'partial', 'unavailable')");
		});
		modelBuilder.Entity<SearchImportRow>().Property(row => row.PayloadHash).HasMaxLength(64);
		modelBuilder.Entity<SearchImportRow>().Property(row => row.ContextHash).HasMaxLength(64);
		modelBuilder.Entity<SearchImportRow>().Property(row => row.RawCsvSha256).HasMaxLength(64);
		modelBuilder.Entity<SearchImportRow>().Property(row => row.ContentJson).HasColumnType("jsonb");
		modelBuilder.Entity<SearchImportRow>().HasIndex(row => new { row.PersistedAtUtc, row.Id });
		modelBuilder.Entity<SearchImportRow>().ToTable("search_imports", table =>
		{
			table.HasCheckConstraint("ck_search_imports_bounds", "series_count BETWEEN 1 AND 8 AND point_count BETWEEN 1 AND 360 AND octet_length(raw_csv) <= 65536");
			table.HasCheckConstraint("ck_search_imports_hashes", "payload_hash ~ '^[A-Fa-f0-9]{64}$' AND context_hash ~ '^[A-Fa-f0-9]{64}$' AND raw_csv_sha256 ~ '^[A-Fa-f0-9]{64}$'");
		});
		modelBuilder.Entity<SnapshotResultRow>().HasOne<AnalysisSnapshotRow>().WithMany().HasForeignKey(row => row.SnapshotId).OnDelete(DeleteBehavior.Cascade);
		modelBuilder.Entity<ExportJobRow>().HasOne<JobRow>().WithOne().HasForeignKey<ExportJobRow>(row => row.JobId).OnDelete(DeleteBehavior.Cascade);
		modelBuilder.Entity<ExternalEntityRow>().HasIndex(row => new { row.SourceId, row.EntityKind, row.ExternalEntityId }).IsUnique();
		modelBuilder.Entity<ExternalEntityRow>().Property(row => row.ChannelId).HasMaxLength(128);
		modelBuilder.Entity<ExternalEntityRow>().Property(row => row.MetadataProvenance).HasMaxLength(2048);
		modelBuilder.Entity<ExternalEntityRow>().Property(row => row.MetadataQuality).HasMaxLength(16);
		modelBuilder.Entity<ExternalEntityRow>().Property(row => row.Description).HasMaxLength(5000);
		modelBuilder.Entity<ExternalEntityRow>().Property(row => row.Tags).HasColumnType("text[]");
		modelBuilder.Entity<ExternalEntityRow>().Property(row => row.ContentMetadataProvenance).HasMaxLength(2048);
		modelBuilder.Entity<ExternalEntityRow>().ToTable(table => table.HasCheckConstraint("ck_external_content_metadata", """
			(metadata_quality IS NULL OR metadata_quality IN ('observed','manual'))
			AND (duration_seconds IS NULL OR duration_seconds >= 0)
			AND (tags IS NULL OR cardinality(tags) <= 250 AND octet_length(array_to_string(tags,',')) <= 2000)
			AND ((content_metadata_observed_at_utc IS NULL AND content_metadata_provenance IS NULL
			  AND description IS NULL AND tags IS NULL AND duration_seconds IS NULL)
			 OR (content_metadata_observed_at_utc IS NOT NULL AND content_metadata_provenance IS NOT NULL))
			"""));
		modelBuilder.Entity<GameRow>().HasIndex(row => new { row.Name, row.UniverseId });
		modelBuilder.Entity<GameRow>().Property(row => row.Description).HasMaxLength(4096);
		modelBuilder.Entity<GameRow>().Property(row => row.DescriptionProvenance).HasMaxLength(128);
		modelBuilder.Entity<GameRow>().Property(row => row.GameUrl).HasMaxLength(2048);
		modelBuilder.Entity<GameRow>().Property(row => row.CreatorType).HasMaxLength(16);
		modelBuilder.Entity<GameRow>().Property(row => row.MetadataProvenance).HasMaxLength(2048);
		modelBuilder.Entity<GameRow>().Property(row => row.MetadataQuality).HasMaxLength(16);
		modelBuilder.Entity<GameRow>().Property(row => row.IconUrl).HasMaxLength(2048);
		modelBuilder.Entity<GameRow>().Property(row => row.IconProvenance).HasMaxLength(2048);
		modelBuilder.Entity<GameRow>().ToTable(table => table.HasCheckConstraint("ck_games_official_metadata", """
			(metadata_quality IS NULL OR metadata_quality IN ('observed','manual'))
			AND ((creator_id IS NULL AND creator_type IS NULL) OR (creator_id IS NOT NULL AND creator_type IS NOT NULL AND creator_id > 0 AND creator_type IN ('User','Group')))
			AND (game_url IS NULL OR (root_place_id IS NOT NULL AND game_url='https://www.roblox.com/games/'||root_place_id::text))
			AND ((icon_url IS NULL AND icon_observed_at_utc IS NULL AND icon_provenance IS NULL)
			 OR (icon_url IS NOT NULL AND icon_observed_at_utc IS NOT NULL AND icon_provenance IS NOT NULL))
			"""));
		modelBuilder.Entity<GameObservationRow>().HasIndex(row => new { row.UniverseId, row.MetricKey, row.ObservedAtUtc, row.Id });
		modelBuilder.Entity<ExternalObservationRow>().HasIndex(row => new { row.EntityId, row.MetricKey, row.ObservedAtUtc, row.Id });
		modelBuilder.Entity<ClassificationRow>().HasIndex(row => new { row.TargetKind, row.TargetId, row.LabelType, row.Id });
		modelBuilder.Entity<ClassificationRow>().HasIndex(row => new { row.Status, row.TargetKind, row.TargetId, row.Id });
		modelBuilder.Entity<ClassificationRow>().Property(row => row.Status).HasDefaultValue("accepted");
		modelBuilder.Entity<ClassificationRow>().Property(row => row.EvidenceCurrent).HasDefaultValue(true);
		modelBuilder.Entity<ClassificationRow>().Property(row => row.EvidenceJson).HasColumnType("jsonb");
		modelBuilder.Entity<ClassificationRow>().ToTable("classifications", table =>
			table.HasCheckConstraint("ck_classifications_status", "status IN ('suggested', 'accepted', 'rejected')"));
		modelBuilder.Entity<NoteRow>().HasIndex(row => new { row.TargetKind, row.TargetId, row.CreatedAtUtc, row.Id });
		modelBuilder.Entity<JobRow>().HasIndex(row => new { row.JobType, row.SourceId, row.Status, row.AvailableAtUtc, row.Priority, row.JobId });
		modelBuilder.Entity<JobRow>().HasIndex(row => new { row.Status, row.LeaseUntilUtc });
		modelBuilder.Entity<JobRow>().Property(row => row.PayloadJson).HasColumnType("jsonb");
		modelBuilder.Entity<JobRow>().Property(row => row.CheckpointJson).HasColumnType("jsonb");
		modelBuilder.Entity<AnalysisSnapshotRow>().Property(row => row.GamesJson).HasColumnType("jsonb");
		modelBuilder.Entity<AnalysisSnapshotRow>().Property(row => row.InputsJson).HasColumnType("jsonb");
		modelBuilder.Entity<JobRow>().ToTable("jobs", table =>
		{
			table.HasCheckConstraint("ck_jobs_status", "status IN ('queued', 'running', 'completed', 'failed')");
			table.HasCheckConstraint("ck_jobs_attempts", "max_attempts BETWEEN 1 AND 100 AND attempt_count BETWEEN 0 AND max_attempts");
		});

		foreach (var entity in modelBuilder.Model.GetEntityTypes())
		{
			foreach (var property in entity.GetProperties())
			{
				property.SetColumnName(ToSnakeCase(property.Name));
				if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
				{
					property.SetColumnType("numeric");
				}
			}
		}
	}

	private static string ToSnakeCase(string name) => Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant();

	private static void ConfigureObservation<T>(EntityTypeBuilder<T> entity) where T : ObservationRow
	{
		entity.HasKey(row => row.Id);
		entity.HasIndex(row => row.SemanticKey).IsUnique();
		entity.Property(row => row.SemanticKey).HasMaxLength(64);
		entity.Property(row => row.PayloadHash).HasMaxLength(64);
		entity.ToTable(table => table.HasCheckConstraint($"ck_{entity.Metadata.GetTableName()}_window", "window_start_utc <= window_end_utc"));
	}

	private EntityTypeBuilder<T> Configure<T>(EntityTypeBuilder<T> entity, string tableName) where T : RetainedRow
	{
		entity.HasBaseType((Type?)null);
		entity.ToTable(tableName, table => table.HasCheckConstraint($"ck_{tableName}_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'"));
		entity.HasQueryFilter(row => row.ExpiresAtUtc > RetentionNowUtc);
		entity.HasIndex(row => row.ExpiresAtUtc);
		return entity;
	}

	private void PrepareRetention()
	{
		var now = RetentionNowUtc;
		foreach (var entry in ChangeTracker.Entries<RetainedRow>())
		{
			if (entry.State == EntityState.Added)
			{
				if (entry.Entity.PersistedAtUtc == default)
				{
					entry.Entity.PersistedAtUtc = now;
				}
				if (entry.Entity.ExpiresAtUtc == default)
				{
					entry.Entity.ExpiresAtUtc = entry.Entity.PersistedAtUtc.AddDays(45);
				}
			}
			else if (entry.State == EntityState.Modified && (entry.Property(row => row.PersistedAtUtc).IsModified || entry.Property(row => row.ExpiresAtUtc).IsModified))
			{
				throw new InvalidOperationException("Retention timestamps are immutable.");
			}
		}
	}
}

