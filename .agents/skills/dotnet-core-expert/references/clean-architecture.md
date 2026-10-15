# Architecture and CQRS: choose by need

The architecture must **fit the existing solution and its complexity**. This file offers options; it does **not** require Clean Architecture, MediatR, CQRS, DDD, multiple class libraries, or repository wrappers.

For this Roblox Backend Trends repository, Clean/Onion layers, separate source adapter projects and source process isolation are already accepted in design section 3; read the [project profile](roblox-story.md). Use the decision guide for unresolved choices, not to replace that design with the initial API scaffold.

## Decision guide

| Project situation | Prefer | Introduce more structure when |
| --- | --- | --- |
| Small API / thin service | Endpoint groups + cohesive services + EF Core context | Use cases grow, independent testing gets difficult, integrations spread |
| Medium modular application | Feature folders, explicit application services, clear domain invariants, dedicated infrastructure integrations | Multiple modules share a complex workflow or implementation boundaries become unstable |
| Large domain / long-lived application | Domain, Application, Infrastructure, API boundaries where useful | A layered dependency direction solves a *real* change/testing/team problem |
| Multiple independent source workers | Shared contracts + separate adapter/worker projects | Only when process isolation is required; do not assume message brokers or distributed services |

Do not create a separate interface for a single trivial class or wrap `DbContext` in generic CRUD repositories without a purpose. EF Core already provides repository/unit-of-work-like behavior. A domain-specific abstraction is useful when it isolates an external dependency, a mutable source, or a complex contract.

## Boundaries when layering is warranted

```text
Domain (pure models, invariants, deterministic calculations)
    ^
Application (use cases, coordination, ports needed by use cases)
    ^                       ^
Web API (transport)       Infrastructure (EF Core, HTTP, Redis, Drive)
```

- Domain does not depend on `HttpContext`, controllers, EF Core or environment configuration.
- Application coordinates domain logic and persistence/remote calls but does not return HTTP `IResult`.
- Infrastructure owns actual database/client integrations. Web API maps requests, authentication and responses.
- WinForms is a client of the API; it does not reference server `DbContext` or infrastructure entities.
- A feature-oriented modular monolith is often sufficient. Independent workers are separate processes only where the project requires it, not an excuse for extra service meshes.

## CQRS and MediatR are optional

**Separating reads from writes conceptually** can be useful without a mediator package. Consider an explicit query class/handler when the read model is complex, caching differs, or tests benefit from a stable boundary. Consider MediatR only if the existing project uses it or its pipeline/dependency-indirection value has been agreed.

Avoid:

- `CreateFooCommand`, handler, validator, repository and mapper generated for every two-line endpoint by default.
- A domain model that only forwards properties and has no invariants.
- Double validation work at every layer without a trust-boundary reason.
- Domain logic depending on EF `DbSet` or on an ASP.NET type.

## Example: deterministic domain calculation

This code is **an isolated example**, not a mandate to use these exact rules for trend classification.

```csharp
public static class ChangeCalculator
{
    // Null means the percentage change is undefined for a zero baseline.
    public static decimal? RelativeChange(long previous, long current)
    {
        if (previous < 0 || current < 0)
            throw new ArgumentOutOfRangeException(nameof(previous),
                "Metrics must be non-negative.");

        return previous == 0
            ? null
            : ((decimal)current - previous) / previous;
    }
}
```

Business decisions about what counts as "peak", "rising" or "declining" belong to the product specification and need edge-case tests. Do not invent thresholds or infer source metric comparability.

## Design review checklist

1. Does the design preserve existing routes, JSON, database compatibility and service lifetimes?
2. Are invariants testable without a web server or database where practical?
3. Are side effects explicit, cancellation propagated and commits located at a clear transaction boundary?
4. Are new interfaces/dependencies justified by a second implementation, a testing seam or a true architectural boundary?
5. Is the worker/adapter fault boundary independent of other data sources where the product requires isolation?
6. If complexity was introduced, is its benefit explicit and measurable?

## Tests

- Unit-test deterministic calculations, invariant failures, and idempotency key generation.
- Integration-test EF mappings, unique constraints, actual PostgreSQL behavior and API serialization.
- Contract-test API responses consumed by desktop/other clients.
- Use the test framework already present (xUnit, NUnit, MSTest, etc.); do not add a new one merely to match an example.

Further reading: https://learn.microsoft.com/aspnet/core/fundamentals/dependency-injection
