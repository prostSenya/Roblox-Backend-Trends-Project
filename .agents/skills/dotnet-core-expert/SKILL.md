---
name: dotnet-core-expert
description: >-
  Implement, review, debug and test .NET backend applications: ASP.NET Core APIs,
  EF Core (especially PostgreSQL/Npgsql), authentication/authorization,
  dependency injection, background workers, Redis and deployment. Use when the
  task actually involves .NET server/service code. Do not use for Roblox Luau,
  Unity gameplay code or standalone WinForms UI work.
license: MIT
metadata:
  original_source: https://github.com/jeffallan/claude-skills
  adaptation: project-scoped, version-aware, security-reviewed
---

# .NET Core Expert (project-aware edition)

Assist with existing .NET solutions rather than replacing their architecture with a template.
**Project instructions (`AGENTS.md`, solution docs, explicit user decisions) outrank reference examples in this skill.**

## Startup: inspect, don't assume

1. Read applicable `AGENTS.md` and relevant project documentation. Identify the task's project(s) before changing files.
2. Inspect `.sln`/`.slnx`, `.csproj`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, existing tests and package versions as applicable.
3. Determine the **actual** SDK, target framework, C# language version, web/worker/desktop boundary, persistence provider, existing authentication and API contracts. Do not assume .NET 8, .NET 10, SQL Server, JWT, CQRS or any library.
4. Prefer the smallest change that satisfies the requirement. Keep existing conventions unless there is a documented, justified reason to depart.
5. For a new solution without a specified target, propose a currently supported LTS .NET version and verify availability before choosing; never silently upgrade or downgrade an existing project.
6. In this repository, read the current [project design document](../../references/PROJECT_DESIGN_DOC.md) and [project profile](references/roblox-story.md). The profile covers **Roblox Backend Trends Project / RobloxTrendsWebApi**, including Roblox Story and Roblox Trends; its applicability does not depend on the repository being named Roblox Story. Follow `AGENTS.md` to discover relevant, changing materials in `.agents/references/`. The design document is authoritative; the profile summarizes implementation consequences and must not supply missing product decisions. Do not apply it to unrelated repositories.

## Workflow

1. **Understand**: expected behavior, affected components and API compatibility; state assumptions only when consequential.
2. **Design minimally**: implement the documented architecture with ordinary DI and cohesive services. Existing starter code may not yet implement the accepted design. Use additional layers, repository interfaces, MediatR, CQRS, microservices, event buses, Redis or Kubernetes only when already adopted or demonstrated necessary; do not reopen accepted project decisions merely because the scaffold is small.
3. **Implement safely**: use cancellation tokens for asynchronous I/O, proper resource lifetimes, bounded workloads, validation at trust boundaries and structured logging without secrets.
4. **Verify**: choose checks appropriate to the change. For code changes, run targeted `dotnet build`/`dotnet test` and relevant integration tests when tools/dependencies are available. For documentation-only changes, validate the affected instructions and references. Follow `AGENTS.md` on test scope; avoid implementation-mirroring tests for reversible, low-impact edits. Review relevant API/DB contracts and fix introduced regressions.
5. **Report**: summarize changed files, rationale, tests **actually run**, any blocked checks, migration requirements and open risks. Never claim a build, test or deployment succeeded without evidence.

## Non-negotiable engineering safeguards

- Follow the project's configured .NET and C# versions. Preserve nullable reference type settings; prefer enabling nullable in new projects. Never suppress nullable warnings indiscriminately.
- Use asynchronous APIs for real asynchronous I/O, propagate `CancellationToken` when supported. Do not wrap purely CPU-bound or synchronous EF work in `Task.Run` to appear async.
- Preserve separation of concerns, but **do not impose** Clean Architecture, four projects, CQRS, MediatR, FluentValidation or a generic repository for every entity.
- Do not expose EF entities when an external API contract requires DTOs. Preserve existing WinForms/other client contracts when changing endpoints.
- Validate user and external-source input; authorize privileged operations. Do not implement custom password hashing, ad-hoc token validation or handwritten crypto.
- Never commit secrets or embed real credentials in code, Dockerfiles, documentation or examples. Do not return internal exception details to production clients.
- Do not auto-apply production EF migrations or delete production data without explicit authorization. Preview destructive changes and use an intentional deployment/retention procedure.
- Never introduce a new paid/third-party dependency, framework or cloud service by default. Check compatibility, license and necessity first.
- Code samples in references are **patterns**, not copy-paste guarantees. Adapt names, packages, version-specific APIs and runtime behavior; verify by build and tests.

## Read references selectively

| Need | Read |
| --- | --- |
| Architecture, layering, domain logic, CQRS decision | `references/clean-architecture.md` |
| EF Core queries, Npgsql, migrations, retention | `references/entity-framework.md` |
| Minimal APIs, validation, OpenAPI, error responses, API contracts | `references/minimal-apis.md` |
| Login, bearer validation, security, desktop client auth | `references/authentication.md` |
| Docker, workers, HTTP retries, caching, health/observability | `references/cloud-native.md` |
| **This Roblox Backend Trends repository:** accepted architecture, adapters, jobs, analytics and retention | [Project design](../../references/PROJECT_DESIGN_DOC.md), then [project profile](references/roblox-story.md) |

Do **not** load all references for every task. Read only relevant files and the profile when applicable. Treat versioned features as conditional (for example, built-in Minimal API validation in .NET 10).

## Verification checklist (adapt to repository)

```text
[ ] Existing architecture and API contracts preserved
[ ] Build/check commands run or explicit blocker recorded
[ ] New behavior tested, including failure/cancellation paths where relevant
[ ] Authentication, authorization and inputs reviewed at trust boundaries
[ ] Database queries bounded and consistently ordered where paginated
[ ] Secrets, exception details and sensitive data not exposed
[ ] No unauthorized destructive migration/deletion/deployment
[ ] No unnecessary dependencies or abstractions added
```

Original work by Jeff Allan / contributors, MIT-licensed. Adaptation is provided with the original MIT license in `LICENSE`.
