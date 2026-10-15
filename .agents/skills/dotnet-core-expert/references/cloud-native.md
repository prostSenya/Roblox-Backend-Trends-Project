# .NET deployment, Docker, independent workers and caching

Use these patterns **only if the solution needs them**. A Dockerized backend with separate C# source workers does not automatically require microservices, Kubernetes, an event bus, service discovery, or distributed transactions. Respect the repo's project layout and runtime versions.

## Dockerfile: multi-stage, version-matched, non-root

**Illustrative** single-API entrypoint with `src/Api/Api.csproj` and output `Api.dll`; change project paths and DLL name to match reality. `10.0` is an **example for a net10.0 project**, not a directive to upgrade or downgrade existing code.

```dockerfile
# Build context: solution root. Adjust version to actual TargetFramework.
ARG DOTNET_VERSION=10.0
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/Api/Api.csproj
RUN dotnet publish src/Api/Api.csproj -c Release -o /app/publish \
    --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "Api.dll"]
```

- Ensure the Docker build context contains all referenced project files and assets. Use a `.dockerignore` for `bin/`, `obj/`, `.git/`, IDE files, `.env`, user secrets and other private files.
- Pin appropriate supported runtime/SDK patch or digest per deployment policy; base image version must be compatible with the compiled target framework.
- `$APP_UID` is supplied by modern Microsoft .NET Linux runtime images (8+); verify behavior if the image or OS changes.
- Build WinForms on its appropriate platform and distribute it separately. **Do not** containerize desktop WinForms just because the backend uses Docker.

## Docker Compose for **local development only**

This example assumes a project named `src/Api/Api.csproj`, PostgreSQL 18, and a local **gitignored** `.env` containing `POSTGRES_PASSWORD=...`. It is intentionally **not** a production secret-management template.

```yaml
services:
  db:
    image: postgres:18
    environment:
      POSTGRES_DB: app_dev
      POSTGRES_USER: app_dev
      POSTGRES_PASSWORD: ${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD in an ignored .env}
    volumes:
      - pgdata:/var/lib/postgresql
    ports:
      - "127.0.0.1:5434:5432"
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U \"$$POSTGRES_USER\" -d \"$$POSTGRES_DB\""]
      interval: 10s
      timeout: 5s
      retries: 5

  redis:
    image: redis:7-alpine
    # Internal network only; no host port by default.

  api:
    build: .
    environment:
      ASPNETCORE_HTTP_PORTS: "8080"
      ConnectionStrings__Main: "Host=db;Port=5432;Database=app_dev;Username=app_dev;Password=${POSTGRES_PASSWORD:?Missing local dev password}"
      ConnectionStrings__Redis: "redis:6379"
    ports:
      - "127.0.0.1:8080:8080"
    depends_on:
      db:
        condition: service_healthy

volumes:
  pgdata:
```

- PostgreSQL **18+** stores its data under version-specific subdirectories; mount the named volume at **`/var/lib/postgresql`**. PostgreSQL **17 and older** images have different default volume guidance. Verify the image version before changing volume paths or upgrading database majors.
- For a host-run API use `Host=localhost;Port=5434`, **not** the internal service hostname `db`. Inside Compose the API connects to `Host=db;Port=5432`.
- For **production**, supply secrets using a secret manager, orchestrator secret files or another approved secret-injection mechanism; never commit `.env` with passwords, and don't assume dev Compose environment variables are sufficiently protected.
- Production data volumes, backups, TLS, DB permissions, worker scheduling and Redis persistence should follow the actual deployment requirements. Redis is a cache, not PostgreSQL's replacement.

## Source-isolated worker execution

Preserve the source failure boundaries specified by the product. This project requires a separate adapter `.csproj` per source and isolated source processes/containers; it does not require a separate worker executable project for each source. Follow the [project profile](roblox-story.md) and approved composition. Each source execution owns its remote HTTP client, quotas, logs and retry budget while sharing source-agnostic observation contracts.

A `BackgroundService` is a singleton and has no implicit DI scope. After the runner claims a persisted job, execute its scoped work in a fresh async scope. This illustrative lifetime snippet assumes the real job runner, `scopeFactory`, `jobId`, `stoppingToken` and a scoped `IJobProcessor` already exist:

```csharp
await using var scope = scopeFactory.CreateAsyncScope();
var processor = scope.ServiceProvider.GetRequiredService<IJobProcessor>();
await processor.ProcessAsync(jobId, stoppingToken);
```

Register scoped processors and the hosted runner in the appropriate worker executable. Use the approved persistent jobs/status model, scheduler and checkpoint/recovery rules. This snippet does not implement job claiming, concurrency control, scheduling or retries; do not replace that model with an arbitrary polling interval. Distinguish transient source failures, fatal configuration errors and expected cancellation; update job status and telemetry accordingly.

- Set timeouts and bounded concurrency per source; pass cancellation tokens to HTTP, database and delays.
- For HTTP 429, honor `Retry-After` where applicable and rate budgets. Exponential backoff with jitter is useful for transient errors; avoid retry storms.
- The `Microsoft.Extensions.Http.Resilience` package can provide `AddStandardResilienceHandler()`. **Its standard retries include 429 and can retry unsafe methods by default**; disable retries for unsafe HTTP methods unless the request is intentionally idempotent.

```csharp
// Snippet; only when Microsoft.Extensions.Http.Resilience is installed and needed.
builder.Services.AddHttpClient("ExternalSource")
    .AddStandardResilienceHandler(options =>
        options.Retry.DisableForUnsafeHttpMethods());
```

- Implement idempotent ingestion (unique source/record/observation key), restart checkpoints and explicit responses to duplicate/out-of-order data.
- Do not silently swallow configuration errors, ignore terms/quotas, or report healthy ingestion after repeated failures. Distinguish transient source failure from fatal misconfiguration.

## Redis: cache-aside, TTL and invalidation

- PostgreSQL stores authoritative records. Redis entries are **recomputable** and have bounded expiry (TTL) appropriate to data freshness.
- Cache keys must include any relevant source, region, parameters and authorization scope to avoid cross-user data leaks.
- Invalidate or version cache keys after source updates/deletions. Cached API payloads must not expose expired application rows while waiting for cleanup; enforce visibility on cache hits and cap/invalidate entries at relevant row expiry. On cache outages, use bounded fallback according to the load/circuit-breaker policy; unavailable cache must not produce incorrect or fabricated results.
- Never assume Redis serialization changes automatically update WinForms/API DTO compatibility. Test invalidation, expiry and outage behavior.

Illustrative API registration (requires appropriate StackExchange.Redis cache package):

```csharp
builder.Services.AddStackExchangeRedisCache(options =>
    options.Configuration = builder.Configuration.GetConnectionString("Redis"));
```

For actual use, validate required configuration instead of silently constructing an unusable provider. In this project Redis is required in the target deployment; runtime outage degradation is a correctness requirement and does not make the deployment component optional. Other repositories may have an explicitly approved optional-cache policy.

## Health, telemetry and cleanup

- **Liveness**: can the worker/API process continue functioning? Avoid making a third-party API outage kill an otherwise healthy process.
- **Readiness**: can the API serve its required dependencies? Verify PostgreSQL health when required; external sources may be reported as separate degraded signals.
- Structured log properties: source, cycle ID, status, attempt, duration, retry reason, request correlation IDs. **Never** log token/password/PII-bearing payloads.
- Measure ingestion lag, backoff counts, 429 rates, DB errors, Redis misses and deletion results. Add OpenTelemetry/Serilog only if existing tooling or a concrete need justifies them.
- For retention jobs: approved cutoff semantics and maximum age, FK-safe batch deletion, idempotency, dry-run/count reporting, UTC boundary tests, cache invalidation and an approved production operation plan. The [project profile](roblox-story.md) explains the 45-day upper bound for all application rows and immediate API filtering independently of cleanup; configuration cannot extend the bound.

Docs: https://learn.microsoft.com/dotnet/core/extensions/scoped-service · https://learn.microsoft.com/dotnet/core/resilience/http-resilience · https://hub.docker.com/_/postgres
