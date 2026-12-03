using Roblox.Trends.Api.Endpoints;
using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Application.Exports;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Cache;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Sources;

var builder = WebApplication.CreateBuilder(args);
// Local native clients use a loopback API with local diagnostics.
// Public hosting retains the production HTTPS pipeline.
var localDesktop = builder.Configuration.GetValue<bool>("RobloxTrends:LocalDesktop");
RemoteAccessProfile remoteAccess = RemoteAccessConfiguration.Read(builder.Configuration, localDesktop);
if (localDesktop)
{
	builder.WebHost.UseUrls("http://127.0.0.1:5167");
}

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BackendExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddSingleton<ITrendCatalog, UnconfiguredBackend>();
builder.Services.AddSingleton<IAnalysisJobs, UnconfiguredBackend>();
builder.Services.AddSingleton<IReportReader, UnconfiguredBackend>();
builder.Services.AddScoped<IProductRankingsReader, SnapshotProductRankingsReader>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddRemoteAccess(remoteAccess);
builder.Services.AddSingleton<IExportJobs, UnconfiguredBackend>();
builder.Services.AddSingleton<ICollectionJobs, UnconfiguredBackend>();
builder.Services.AddSingleton<IExternalCollectionJobs, UnconfiguredBackend>();
builder.Services.AddSingleton<IExternalObservationReader, UnconfiguredBackend>();
builder.Services.AddSingleton<IContentClassification, UnconfiguredBackend>();
builder.Services.AddSingleton<IGoogleTrendsImports, UnconfiguredBackend>();
builder.Services.AddSingleton<IRobloxDiscoveryJobs, UnconfiguredBackend>();
builder.Services.AddSingleton<IReadinessProbe, UnconfiguredReadinessProbe>();
builder.Services.AddSingleton<IChartsMonitoringReader, UnconfiguredChartsMonitoringReader>();
builder.Services.AddSingleton<ICandidateMonitoringReader, UnconfiguredCandidateMonitoringReader>();
builder.Services.AddTrendSources(builder.Configuration);
// Task 50: explicit, expiring operator hints. These do not prove launcher ownership.
builder.Services.AddSingleton(MonitoringExpectedWorkersConfiguration.Read(builder.Configuration));
var connection = builder.Configuration.GetConnectionString("Trends");
if (string.IsNullOrWhiteSpace(connection) == false)
{
	builder.Services.AddTrendsPersistence(connection, new CandidateMonitoringLimits(
        builder.Configuration.GetValue("Worker:CandidateMonitoring:MaximumJobsPerTick", 8),
        builder.Configuration.GetValue("Worker:CandidateMonitoring:MaximumCandidatesPerTick", 32)));
	builder.Services.AddTrendsSearchImports();
	builder.Services.AddScoped<IRobloxDiscoveryJobs, RobloxDiscoveryJobs>();
	builder.Services.AddTrendsAnalysis();
	builder.Services.AddTrendsGoogleDrive(builder.Configuration);
	var redis = builder.Configuration.GetConnectionString("Redis");
	if (string.IsNullOrWhiteSpace(redis) == false)
	{
		builder.Services.AddTrendsSnapshotCache(redis);
	}
	builder.Services.AddScoped<ICollectionJobs, CollectionJobs>();
	builder.Services.AddScoped<CollectionJobHandler>();
	builder.Services.AddScoped<IExternalCollectionJobs, ExternalCollectionJobs>();
	builder.Services.AddScoped<ExternalCollectionJobHandler>();
	builder.Services.AddScoped<IReadinessProbe, PostgresReadinessProbe>();
}

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (remoteAccess.AuthEnabled)
{
	app.UseRemoteTransportGuard();
	app.UseAuthentication();
	app.UseAuthorization();
	app.UseConsumerContractGuard();
}

if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
}
else if (localDesktop == false)
{
	app.UseHsts();
}

app.MapGet("/health/live", () => Results.Ok(new { status = "healthy" }))
	.WithName("Liveness").WithTags("Health").AllowAnonymous();
app.MapGet("/health/ready", async (IReadinessProbe probe, CancellationToken cancellationToken) =>
	await probe.GetErrorAsync(cancellationToken) is { } error
		? BackendHttpResults.Unavailable(error)
		: Results.Ok(new { status = "ready" }))
	.WithName("Readiness").WithTags("Health").ProducesProblem(503);
app.MapTrendEndpoints();
app.MapReportDownloadEndpoints();
app.MapReportListEndpoints();
app.MapProductRankingsEndpoints();
app.MapDashboardHistoryEndpoints();
app.MapBackendCapabilitiesEndpoints(localDesktop, string.IsNullOrWhiteSpace(connection) == false);
app.MapClassificationEndpoints();
app.MapSearchImportEndpoints();
app.MapRobloxDiscoveryEndpoints();
app.MapRobloxDiscoveryCatalogEndpoints();
app.MapChartsMonitoringEndpoints();
if (localDesktop || remoteAccess.AuthEnabled)
{
	app.MapMonitoringDiagnosticsEndpoints();
	app.MapMonitoredGamesEndpoints();
	app.MapGameGrowthCardEndpoints();
}
if (string.IsNullOrWhiteSpace(connection) == false)
{
	app.MapSchedulerControlEndpoints(remoteAccess.AuthEnabled);
}
app.MapCandidateMonitoringEndpoints(builder.Configuration.GetValue<bool>("Worker:EnableCatalogMonitoring"));
app.MapGameGrowthEndpoints();
app.MapLabelTrendEndpoints();
app.MapEarlyTrendSignalEndpoints();
app.MapTrendLifecycleEndpoints();
app.MapTrendOpportunityEndpoints();
app.MapMechanicThemeCombinationEndpoints();
app.MapTrendDiscoveryFeedEndpoints();
app.Run();

public partial class Program;
