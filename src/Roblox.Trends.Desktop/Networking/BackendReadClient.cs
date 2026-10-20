using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Desktop.Bootstrap;

namespace Roblox.Trends.Desktop.Networking;

internal enum ApiReadState
{
    Success,
    Empty,
    Unauthorized,
    NotFound,
    Expired,
    ServerError,
    UnexpectedResponse,
    InvalidPayload,
    Offline,
    TimedOut
}

internal sealed record ApiReadResult<T>(
    ApiReadState State,
    T? Value = default,
    int? HttpStatus = null,
    string? Error = null,
    string? CorrelationId = null);

internal interface IBackendReadClient
{
    Task<ApiReadResult<T>> GetAsync<T>(string relativeRoute, CancellationToken cancellationToken);
}

// Generic read-only transport for future server-generated Contracts DTOs. No DTOs
// are copied here, and no unsupported API route is silently assumed.
internal sealed class BackendReadClient(IHttpClientFactory clients, ILogger<BackendReadClient> logger) : IBackendReadClient
{
    private const long MaxJsonBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ApiReadResult<T>> GetAsync<T>(string relativeRoute, CancellationToken cancellationToken)
    {
        ValidateRelativeRoute(relativeRoute);
        try
        {
            using HttpClient client = clients.CreateClient(ServiceRegistration.BackendClientName);
            using HttpRequestMessage request = new(HttpMethod.Get, relativeRoute);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using HttpResponseMessage response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            int status = (int)response.StatusCode;
            string? correlationId = BackendProblemReader.CorrelationId(response);

            if (!response.IsSuccessStatusCode)
            {
                string? title = await BackendProblemReader.ReadMessageAsync(response, cancellationToken);
                ApiReadState errorState = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ApiReadState.Unauthorized,
                    HttpStatusCode.NotFound => ApiReadState.NotFound,
                    HttpStatusCode.Gone => ApiReadState.Expired,
                    _ when status >= 500 => ApiReadState.ServerError,
                    _ => ApiReadState.UnexpectedResponse
                };
                return new ApiReadResult<T>(errorState, HttpStatus: status, Error: title, CorrelationId: correlationId);
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return new ApiReadResult<T>(ApiReadState.Empty, HttpStatus: status, CorrelationId: correlationId);
            }

            if (response.Content.Headers.ContentLength > MaxJsonBytes)
            {
                return new ApiReadResult<T>(ApiReadState.InvalidPayload, HttpStatus: status,
                    Error: "Ответ превысил лимит 4 МиБ.", CorrelationId: correlationId);
            }

            try
            {
                await response.Content.LoadIntoBufferAsync(MaxJsonBytes, cancellationToken);
                byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                T? value = JsonSerializer.Deserialize<T>(bytes, JsonOptions);
                return value is null
                    ? new ApiReadResult<T>(ApiReadState.Empty, HttpStatus: status, CorrelationId: correlationId)
                    : new ApiReadResult<T>(ApiReadState.Success, value, status, CorrelationId: correlationId);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "Backend returned unrecognized JSON for {Route}", relativeRoute);
                return new ApiReadResult<T>(ApiReadState.InvalidPayload, HttpStatus: status,
                    Error: "Ответ JSON не соответствует ожидаемому контракту.", CorrelationId: correlationId);
            }
            catch (HttpRequestException exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Backend returned an oversized or invalid response for {Route}", relativeRoute);
                return new ApiReadResult<T>(ApiReadState.InvalidPayload, HttpStatus: status,
                    Error: "Не удалось безопасно прочитать ответ (лимит 4 МиБ).", CorrelationId: correlationId);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Backend read timed out for {Route}", relativeRoute);
            return new ApiReadResult<T>(ApiReadState.TimedOut, Error: "Таймаут запроса.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Backend read failed for {Route}", relativeRoute);
            return new ApiReadResult<T>(ApiReadState.Offline, Error: "API недоступен.");
        }
        catch (IOException exception)
        {
            logger.LogWarning(exception, "Backend read connection ended for {Route}", relativeRoute);
            return new ApiReadResult<T>(ApiReadState.Offline, Error: "Соединение оборвано.");
        }
    }

    private static void ValidateRelativeRoute(string relativeRoute)
    {
        // Never allow remote origins, fragments, or path traversal from a caller.
        if (!relativeRoute.StartsWith("api/v1/", StringComparison.Ordinal)
            || relativeRoute.Contains("..", StringComparison.Ordinal)
            || relativeRoute.Contains('\\')
            || relativeRoute.Contains('#')
            || !Uri.TryCreate(relativeRoute, UriKind.Relative, out _))
        {
            throw new ArgumentException("A relative api/v1/ route is required.", nameof(relativeRoute));
        }
    }
}
