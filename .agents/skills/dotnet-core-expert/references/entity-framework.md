# EF Core and PostgreSQL / Npgsql

Use this reference when the solution actually uses EF Core. **Inspect the existing provider and version first.** PostgreSQL/Npgsql examples fit this Roblox Backend Trends project; do not switch another project's provider without authorization. Read the [project profile](roblox-story.md) for its actual observation contract and retention boundaries.

## Provider and DbContext configuration

Required package for a PostgreSQL EF Core project: `Npgsql.EntityFrameworkCore.PostgreSQL`, matched to a compatible EF Core major version. For real projects respect central package management and pinned versions.

```csharp
// Program.cs snippet; requires an existing AppDbContext and the Npgsql EF provider.
var connection = builder.Configuration.GetConnectionString("Main")
    ?? throw new InvalidOperationException("Missing 'Main' connection string.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connection));
```

The following reduced model illustrates EF configuration only. For this project, use the complete `ObservationDto` semantics in design section 9.4, including metric, unit/scale, window, region/language, quality, provenance and adapter version. Derive validation from the actual metric; a generic sample must not impose non-negative values on every derived measurement.

```csharp
// In the Infrastructure project:
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options)
{
    public DbSet<MetricObservation> Observations => Set<MetricObservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}

public sealed class MetricObservation
{
    public long Id { get; private set; }
    public string SourceKey { get; private set; } = string.Empty;
    public string ExternalId { get; private set; } = string.Empty;
    public DateTime ObservedAtUtc { get; private set; }
    public decimal Value { get; private set; }

    private MetricObservation() { } // EF materialization

    public MetricObservation(string sourceKey, string externalId,
        DateTime observedAtUtc, decimal value)
    {
        if (string.IsNullOrWhiteSpace(sourceKey))
            throw new ArgumentException("Source is required.", nameof(sourceKey));
        if (string.IsNullOrWhiteSpace(externalId))
            throw new ArgumentException("External ID is required.", nameof(externalId));
        if (observedAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("UTC instant required.", nameof(observedAtUtc));
        // Apply metric-specific value validation in the complete domain model.

        SourceKey = sourceKey;
        ExternalId = externalId;
        ObservedAtUtc = observedAtUtc;
        Value = value;
    }
}
```

```csharp
// Illustrative mapping with a read index; add the approved idempotency constraint separately.
public sealed class MetricObservationConfiguration
    : IEntityTypeConfiguration<MetricObservation>
{
    public void Configure(EntityTypeBuilder<MetricObservation> builder)
    {
        builder.ToTable("metric_observations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SourceKey).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ExternalId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ObservedAtUtc).IsRequired();
        builder.HasIndex(x => new { x.SourceKey, x.ObservedAtUtc });
    }
}
```

Use `DateTimeOffset`/NodaTime or other temporal types if that is what the solution already standardizes on. Npgsql's PostgreSQL `timestamp with time zone` behavior makes UTC discipline important. For this project the idempotency key must distinguish the actual metric, measurement window and relevant region/language dimensions. Derive it from approved observation semantics before creating a unique constraint; the reduced entity above does not define that key.

## Read queries: projection, tracking, ordering

```csharp
// Assumes an existing `db` AppDbContext, `ct` token and validated `sourceKey`.
// `activeAtReadTime` is an Expression<Func<MetricObservation, bool>> supplied by
// the approved retention policy for this entity and the current UTC read time.
// Use a server-translatable predicate with the actual retention-start fields.
// Small, bounded offset pagination; for very deep pages consider keyset pagination.
var page = Math.Max(1, requestedPage);
var size = Math.Clamp(requestedSize, 1, 100);

var rows = await db.Observations
    .AsNoTracking()
    .Where(activeAtReadTime)
    .Where(x => x.SourceKey == sourceKey)
    .OrderByDescending(x => x.ObservedAtUtc)
    .ThenByDescending(x => x.Id) // unique tiebreaker
    .Skip((page - 1) * size)
    .Take(size)
    .Select(x => new MetricDto(x.Id, x.ExternalId, x.ObservedAtUtc, x.Value))
    .ToListAsync(ct);
```

- Define `MetricDto` as a dedicated API/read model in the actual project. The snippet above assumes it exists.
- Validate `page`/`size` limits and protect against integer overflow in extreme paging; reject excessive offsets or use keyset/cursor pagination.
- `AsNoTracking()` is suitable for read-only projections; tracking is needed when deliberately modifying loaded entities.
- Use `Include()` only when materializing navigations. For DTO projection, EF translates navigation access to SQL joins without always needing `Include()`.
- `AsSplitQuery()` helps some multiple-collection loading scenarios but has tradeoffs (round trips and consistency); benchmark first.
- Compiled queries are an optimization **after profiling**, not a default for every query.
- Don't access a navigation property after `SaveChangesAsync()` and assume it has been loaded. Query/project the return DTO deliberately.

## Writes, idempotency and concurrency

- Treat `DbContext` as **scoped and not thread-safe**; never share it across concurrent tasks. For background jobs, create a fresh async scope or use `IDbContextFactory<T>` as appropriate.
- For duplicate ingestion, derive an idempotency key from source identifiers and real observation semantics. Enforce uniqueness in PostgreSQL; handle `DbUpdateException` for unique violations thoughtfully instead of blind retries.
- Use explicit transactions when multiple commands must commit atomically. Avoid needless transaction wrappers around one `SaveChangesAsync()`.
- For optimistic concurrency, choose a provider-appropriate concurrency token after examining schema and current Npgsql/EF version. Handle `DbUpdateConcurrencyException`; do not copy SQL Server `rowversion`/identity patterns into PostgreSQL.
- `ExecuteUpdateAsync`/`ExecuteDeleteAsync` bypass tracking and `SaveChanges` hooks: check FK dependencies, cache invalidation, transactions and auditing before use.

## Migrations: separate deployment from runtime

These are **sample paths**; replace with real solution files and context names:

```bash
dotnet ef migrations add AddMetricObservations --project src/Infrastructure/Infrastructure.csproj --startup-project src/Api/Api.csproj --context AppDbContext
dotnet ef migrations script --idempotent --project src/Infrastructure/Infrastructure.csproj --startup-project src/Api/Api.csproj --context AppDbContext
# Alternative deployment artifact: dotnet ef migrations bundle (...same project/startup/context options)
```

Review generated SQL and data-loss risk, back up if necessary, and test with the **same provider/version** used in deployment. For production prefer a reviewed SQL script or a migration bundle/job. Do not call `Database.MigrateAsync()` in each application replica by default and never call `EnsureCreated` on an existing migrations-managed production database.

## Retention and deletion

- Derive cutoff and per-entity retention-start timestamps from the approved policy, use UTC and apply consistent boundary semantics across linked records. Configurable settings cannot override a business maximum. In this project, all application rows have a 45-day upper bound; see the [project profile](roblox-story.md).
- Exclude expired rows from reads before pagination/aggregation and from cached API payloads even when cleanup is delayed. Apply the policy to lists, details and job/snapshot reads as applicable. The read example requires the real approved predicate; do not assume observation time is every table's retention start.
- Preview affected table counts; delete in FK-safe order or with explicitly reviewed database cascades, in bounded batches where needed.
- Deletion must include related metadata, reports and stored settings if specified by the project. Clear/invalidate Redis and review exported/backed-up copies if the requirement covers them.
- Use tests for just-before/equal-to/just-after cutoff; no unapproved production deletion.

## Verification priorities

Check migrations on disposable PostgreSQL, unique-key races, stable sort for paged results, query plans/indexes (`EXPLAIN ANALYZE` where appropriate), cancellation, timestamps and API DTO compatibility. Confirm `dotnet test` against an actual database when available.

Docs: https://www.npgsql.org/efcore/ · https://learn.microsoft.com/ef/core/querying/pagination · https://learn.microsoft.com/ef/core/managing-schemas/migrations/applying
