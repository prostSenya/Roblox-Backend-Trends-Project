# PostgreSQL integration tests

Run `dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj` with PostgreSQL available.

For a Windows machine with PostgreSQL installed but no developer state, first run `scripts/Configure-TestPostgres.ps1` from the repository root. It prompts for the password without displaying it, validates connectivity and CREATEDB rights, and configures ROBLOX_TRENDS_TEST_CONNECTION for the current session and Windows user. Defaults: 127.0.0.1:5432, postgres; override with -HostName, -Port, -Username or -PsqlPath. Use -SessionOnly to avoid persistent configuration. No application database is modified. Then the direct dotnet test command works in the same terminal.

CI requires `ROBLOX_TRENDS_TEST_CONNECTION`, a PostgreSQL connection string whose role can create and drop disposable databases. The connection's database is never modified. Each fixture creates its own database named `trends_test_<random GUID>`, runs managed EF migrations there, and removes only that database after testing. Tests in the class run sequentially and reset their own tables between cases.

Local Windows runs can read the developer state file `%LOCALAPPDATA%/RobloxTrends/dev-state.json` when the environment variable is absent. Credentials remain outside the repository and are never printed by the fixture. No source adapters or remote provider APIs are called.
