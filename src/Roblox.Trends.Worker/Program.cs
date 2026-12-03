using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Sources;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Worker;

var builder = Host.CreateApplicationBuilder(args);
var connection = builder.Configuration.GetConnectionString("Trends");
if (string.IsNullOrWhiteSpace(connection))
{
	Console.Error.WriteLine("Worker cannot start: ConnectionStrings:Trends is missing or empty.");
	Console.Error.WriteLine("Set ConnectionStrings__Trends, or configure shared User Secrets and use the Development launch profile.");
	Console.Error.WriteLine("Setup instructions: docs/LOCAL_DATABASE_SETUP.md");
	return 1;
}

var workerSettings = WorkerSettings.Read(builder.Configuration);
var universeScanOptions = UniverseScanSettings.Read(builder.Configuration, workerSettings);
var candidateLimits = new CandidateMonitoringLimits(
	builder.Configuration.GetValue<int?>("Worker:CandidateMonitoring:MaximumJobsPerTick") ?? 8,
	builder.Configuration.GetValue<int?>("Worker:CandidateMonitoring:MaximumCandidatesPerTick") ?? 32);
builder.Services.AddTrendsPersistence(connection, candidateLimits);
builder.Services.AddTrendsAnalysis();
builder.Services.AddTrendsGoogleDrive(builder.Configuration);
builder.Services.AddTrendSources(builder.Configuration);
builder.Services.AddScoped<CollectionJobHandler>();
builder.Services.AddScoped<CatalogStatisticsJobHandler>();
builder.Services.AddScoped<CatalogMetadataJobHandler>();
builder.Services.AddScoped<UniverseScanJobHandler>();
builder.Services.AddSingleton(universeScanOptions);
builder.Services.AddScoped<ExternalCollectionJobHandler>();
builder.Services.AddScoped<RobloxDiscoveryJobHandler>();
builder.Services.AddSingleton(workerSettings);
if (workerSettings.Role == "scheduler" && workerSettings.EnableUniverseScan)
{
	builder.Services.AddHostedService<UniverseScanPeriodicWorker>();
}
if (workerSettings.Role == "scheduler" && workerSettings.EnableCatalogStatistics)
{
	builder.Services.AddHostedService<CatalogStatisticsPeriodicWorker>();
}
if (workerSettings.Role is "collection" or "scheduler" or "cleanup" or "analysis" or "export")
{
    builder.Services.AddSingleton<WorkerHeartbeatState>();
    builder.Services.AddHostedService<WorkerHeartbeatReporter>();
}
var researchSettings = PeriodicResearchSettings.Read(builder.Configuration, workerSettings);
builder.Services.AddSingleton(researchSettings);
if (workerSettings.Role == "scheduler" && researchSettings.AnyEnabled)
{
	builder.Services.AddScoped<PeriodicDiscoveryPlanner>();
	builder.Services.AddHostedService<ResearchSchedulePeriodicWorker>();
}
if (workerSettings.Role == "collection" && workerSettings.SourceId == "roblox" && researchSettings.AnyDiscovery)
{
	builder.Services.AddHostedService<DiscoveryPeriodicWorker>();
}
if (workerSettings.Role == "scheduler" && builder.Configuration.GetValue<bool>("Worker:DashboardHistory:Enabled"))
{
	builder.Services.AddHostedService<DashboardHistoryPeriodicWorker>();
}
// The opt-in alerts evaluator is a separate hosted loop alongside the existing scheduler.
// It does not modify Scheduler job creation, lease handling or collection cadence.
if (workerSettings.EnableAutomaticAlertEvaluation)
{
    builder.Services.AddHostedService<MonitoringAlertsPeriodicWorker>();
}
if (workerSettings.Role == "supervisor")
{
    builder.Services.AddHostedService<WorkerProcessSupervisor>();
}
else if (workerSettings.Role == "alerts_once")
{
    builder.Services.AddHostedService<MonitoringAlertsOneShotWorker>();
}
else if (workerSettings.Role == "lifecycle_once")
{
    builder.Services.AddHostedService<TrendLifecycleOneShotWorker>();
}
else if (workerSettings.Role == "discovery_once")
{
	builder.Services.AddHostedService<DiscoveryOneShotWorker>();
}
else
{
	builder.Services.AddHostedService<TrendWorker>();
}
await builder.Build().RunAsync();
return 0;
