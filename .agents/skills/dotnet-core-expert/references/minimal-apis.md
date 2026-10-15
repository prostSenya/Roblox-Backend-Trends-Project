# ASP.NET Core Minimal APIs (version-aware)

Keep existing Controllers or Minimal APIs if the project already uses them. Do **not** rewrite controllers to Minimal APIs or the reverse without a reason. Treat routes and JSON DTOs as published contracts, especially when a WinForms client consumes them.

## App bootstrap and safe error responses

For a compatible ASP.NET Core project **with `Microsoft.AspNetCore.OpenApi` installed** (typically .NET 9+):

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapGet("/api/status", () => TypedResults.Ok(new StatusResponse("ok")));
app.Run();

public sealed record StatusResponse(string Status);
```

- `AddOpenApi`/`MapOpenApi` generate an OpenAPI document; they do **not** ship an interactive Swagger UI by themselves. Do not add Swashbuckle/Swagger UI without checking existing tooling and a clear need.
- On an existing .NET 8 project, use its supported OpenAPI stack (which may already be Swashbuckle). Do not paste .NET 9+/10-only calls and assume they work.
- A global exception handler should log exceptions server-side; production responses must **not contain** `Exception.Message`, stack traces, SQL text or credentials. `AddProblemDetails` + `UseExceptionHandler` is the usual baseline. Keep error codes consistent across API endpoints.
- Restrict development-only diagnostics to trusted environments.

## Grouping endpoints and typed results

Example **integration snippet**, assuming the project already implements `IMetricReader` and registers it with DI:

```csharp
using Microsoft.AspNetCore.Http.HttpResults;

public sealed record MetricResponse(long Id, string SourceKey, decimal Value);

public interface IMetricReader
{
    Task<MetricResponse?> GetAsync(long id, CancellationToken cancellationToken);
}

public static class MetricEndpoints
{
    public static IEndpointRouteBuilder MapMetrics(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/metrics")
            .WithTags("Metrics");

        group.MapGet("/{id:long}", async Task<Results<Ok<MetricResponse>, NotFound>>
            (long id, IMetricReader reader, CancellationToken ct) =>
        {
            var metric = await reader.GetAsync(id, ct);
            return metric is null
                ? TypedResults.NotFound()
                : TypedResults.Ok(metric);
        });

        return app;
    }
}
```

Invoke `app.MapMetrics()` from the actual composition root. This example does not define the database or DI implementation intentionally; reuse the existing project boundary. Use `201 Created` only for genuinely new resources and point its `Location` header at an existing, addressable GET endpoint. Choose 400/401/403/404/409/429 deliberately; don't turn every failure into 500.

## Input validation

- Validate body, route/query parameters and fields received from external APIs. Validation and authorization are different concerns.
- In **.NET 10**, built-in Minimal API validation is available with `Microsoft.Extensions.Validation` and `builder.Services.AddValidation()`. The code generator discovers validatable types by assembly, so types/endpoints in a separate project may need registration **in that project** as well.
- On older target frameworks, use existing manual validation/endpoint filters or a compatible established library already in the solution. Never install FluentValidation purely because the old skill used it.
- Validate semantically, too: positive page size, bounded result count, allowed source identifier, date range, and cross-field invariants. Data annotations alone do not enforce every business rule.

For .NET 10 only (with the validation package and namespace):

```csharp
// Program.cs; call in the assembly containing validatable endpoint types.
builder.Services.AddValidation();

// DTO example (requires using System.ComponentModel.DataAnnotations):
public sealed record SourceRequest(
    [property: Required, MaxLength(64)] string SourceKey);
```

`AddValidation()` should be placed before `builder.Build()`. The two lines above are **separate location examples**, not a standalone Program.cs.

## Long-running operations and retained data

- In this project, follow design sections 8 and 9 via the [project profile](roblox-story.md): analysis and Google Drive export requests create server jobs and return `202 Accepted` with the specified identifier. Persist the accepted job before acknowledging it; expose the documented status/result contract and safe errors. Keep long-running work outside the request lifetime.
- Preserve the specified `/api/v1` routes and DTOs. The generic metric endpoint above is an integration example, not a replacement for the project API or its full observation contract.
- Apply approved expiry visibility before pagination/aggregation and on detail/status/snapshot reads as applicable. Cached responses must not reintroduce expired rows while cleanup is pending; test both database and cache paths when changing this behavior.

## Compatibility with desktop clients

- Do not rename JSON properties, remove fields, change nullability, redefine timestamps, routes or status codes silently.
- Keep API DTOs distinct from EF persistence entities. Use explicit request/response records or classes according to the existing conventions.
- Preserve reasonable error contract (`ProblemDetails` where already used), pagination and cancellation semantics.
- Use contract/integration tests to detect accidental API changes; update any WinForms client and API together only when the change is explicitly approved.
- Security: enforce authorization on sensitive routes. Don't use `.AllowAnonymous()` merely for testing; don't combine permissive CORS and credentials. WinForms HTTP clients normally do not require browser CORS configuration.

## Quick checklist

```text
[ ] Correct target-framework/API/package versions
[ ] Endpoint registered in existing DI and route structure
[ ] Validation at trust boundaries and consistent ProblemDetails
[ ] Sensitive endpoints authorized
[ ] Cancellation tokens passed to async dependencies
[ ] Stable DTO/status-code contract for consumers
[ ] OpenAPI exposed only under deliberate policy
[ ] Integration/contract tests actually executed when possible
```

Docs: https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis/aspnetcore-openapi · https://learn.microsoft.com/aspnet/core/fundamentals/validation?view=aspnetcore-10.0 · https://learn.microsoft.com/aspnet/core/web-api/handle-errors
