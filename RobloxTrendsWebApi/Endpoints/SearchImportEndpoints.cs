using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class SearchImportEndpoints
{
	private const int MaximumRequestBytes = 512 * 1024;
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public static IEndpointRouteBuilder MapSearchImportEndpoints(this IEndpointRouteBuilder app)
	{
		var api = app.MapGroup("/api/v1/search-imports").WithTags("Search imports");
		api.MapPost("/google-trends", ImportAsync).WithName("ImportGoogleTrends")
			.WithMetadata(new RequestSizeLimitAttribute(MaximumRequestBytes)).Accepts<GoogleTrendsImportRequestDto>("application/json")
			.Produces<GoogleTrendsImportDto>(201).Produces<GoogleTrendsImportDto>()
			.ProducesValidationProblem().ProducesProblem(404).ProducesProblem(409).ProducesProblem(413).ProducesProblem(503);
		api.MapGet("", ListAsync).WithName("GetSearchImports")
			.Produces<PagedResult<GoogleTrendsImportSummaryDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/{id:guid}", GetAsync).WithName("GetSearchImport")
			.Produces<GoogleTrendsImportDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> ImportAsync(HttpRequest request, IGoogleTrendsImports imports, CancellationToken cancellationToken)
	{
		if (request.ContentLength > MaximumRequestBytes)
		{
			return TooLarge();
		}
		if (!request.HasJsonContentType())
		{
			return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
		}
		// Bound the body before deserialization, including requests without a Content-Length header.
		using var body = new MemoryStream();
		byte[] buffer = new byte[8192];
		int read;
		while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
		{
			if (body.Length + read > MaximumRequestBytes)
			{
				return TooLarge();
			}
			await body.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
		}
		GoogleTrendsImportRequestDto? dto;
		try
		{
			dto = JsonSerializer.Deserialize<GoogleTrendsImportRequestDto>(body.GetBuffer().AsSpan(0, (int)body.Length), s_jsonOptions);
		}
		catch (JsonException)
		{
			return BackendHttpResults.Invalid("searchImport", "Provide a valid Google Trends import JSON request.");
		}
		if (dto is null)
		{
			return BackendHttpResults.Invalid("searchImport", "Provide a Google Trends import request.");
		}
		BackendResult<GoogleTrendsImportResultDto> result = await imports.ImportAsync(dto, cancellationToken);
		if (result.Kind == BackendResultKind.Success)
		{
			GoogleTrendsImportResultDto value = result.Value!;
			return value.Created ? Results.Created($"/api/v1/search-imports/{value.Import.Id:D}", value.Import) : Results.Ok(value.Import);
		}
		return Failure(result);
	}

	private static async Task<IResult> GetAsync(Guid id, IGoogleTrendsImports imports, CancellationToken cancellationToken) =>
		id == Guid.Empty ? BackendHttpResults.Invalid("id", "Provide a nonempty import ID.")
			: BackendHttpResults.From(await imports.GetAsync(id, cancellationToken));

	private static async Task<IResult> ListAsync(IGoogleTrendsImports imports, CancellationToken cancellationToken, int page = 1, int pageSize = 25)
	{
		var query = new PageQuery(page, pageSize);
		return query.IsValid ? BackendHttpResults.From(await imports.ListAsync(query, cancellationToken))
			: BackendHttpResults.Invalid("pagination", "Provide valid pagination with pageSize between 1 and 100.");
	}

	private static IResult Failure<T>(BackendResult<T> result) where T : class => result.Kind switch
	{
		BackendResultKind.Invalid => BackendHttpResults.Invalid("searchImport", result.ErrorCode ?? "invalid_google_trends_import"),
		BackendResultKind.Conflict => Results.Problem(statusCode: 409, title: "The import identity conflicts with saved data.",
			extensions: new Dictionary<string, object?> { ["code"] = result.ErrorCode ?? "search_import_conflict" }),
		_ => BackendHttpResults.From(result)
	};

	private static IResult TooLarge() => Results.Problem(statusCode: 413, title: "Import request exceeds 512 KiB.");
}
