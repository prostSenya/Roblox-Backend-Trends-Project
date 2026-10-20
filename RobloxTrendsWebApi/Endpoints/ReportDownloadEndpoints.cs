using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.GoogleDrive;

namespace Roblox.Trends.Api.Endpoints;

internal static class ReportDownloadEndpoints
{
	public static IEndpointRouteBuilder MapReportDownloadEndpoints(this IEndpointRouteBuilder endpoints)
	{
		endpoints.MapGet("/api/v1/reports/{reportId:guid}/download", DownloadAsync)
			.WithName("DownloadReport").WithTags("Reports")
			.Produces<byte[]>(StatusCodes.Status200OK, "application/json", "text/csv")
			.ProducesValidationProblem().ProducesProblem(404).ProducesProblem(413).ProducesProblem(503);
		return endpoints;
	}

	private static async Task<IResult> DownloadAsync(Guid reportId, string? format,
		IAnalysisJobs jobs, HttpContext context, CancellationToken cancellationToken)
	{
		if (reportId == Guid.Empty)
		{
			return BackendHttpResults.Invalid("reportId", "Report ID must not be empty.");
		}
		string selectedFormat = format ?? "json";
		if (selectedFormat is not ("json" or "csv"))
		{
			return BackendHttpResults.Invalid("format", "Download format must be json or csv.");
		}
		var result = await jobs.GetSnapshotAsync(reportId, cancellationToken);
		if (result.Kind != BackendResultKind.Success)
		{
			return BackendHttpResults.From(result);
		}
		try
		{
			ExportFile file = ExportFileBuilder.Build(result.Value!, selectedFormat);
			context.Response.Headers.CacheControl = "no-store";
			return Results.File(file.Content, file.MimeType, file.Name);
		}
		catch (JobExecutionException exception) when (exception.Code == "export_too_large")
		{
			return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge,
				title: "The server report exceeds the export size limit.",
				extensions: new Dictionary<string, object?> { ["code"] = exception.Code });
		}
	}
}
