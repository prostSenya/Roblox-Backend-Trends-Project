using System.Net;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Desktop.Bootstrap;

namespace Roblox.Trends.Desktop.Networking;

internal sealed class BackendProbe(IHttpClientFactory clients, ILogger<BackendProbe> logger) : IBackendProbe
{
    // This route is documented by the backend lifecycle specification. 2xx only
    // proves readiness of its HTTP endpoint; it says nothing about data or workers.
    private const string ReadyRoute = "health/ready";

    public async Task<BackendProbeResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using HttpClient client = clients.CreateClient(ServiceRegistration.BackendClientName);
            using HttpRequestMessage request = new(HttpMethod.Get, ReadyRoute);
            using HttpResponseMessage response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            int status = (int)response.StatusCode;
            string? correlationId = BackendProblemReader.CorrelationId(response);
            DateTimeOffset checkedAt = DateTimeOffset.UtcNow;

            if (response.IsSuccessStatusCode)
            {
                logger.LogInformation("Backend readiness probe returned HTTP {StatusCode}", status);
                return new BackendProbeResult(BackendProbeState.Ready, checkedAt, status,
                    "API сообщил о готовности HTTP endpoint. Совместимость контрактов и сборщики ещё не проверены.", correlationId);
            }

            string? problem = await BackendProblemReader.ReadMessageAsync(response, cancellationToken);
            BackendProbeState state = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => BackendProbeState.AuthenticationRequired,
                HttpStatusCode.NotFound => BackendProbeState.MissingEndpoint,
                HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout
                    => BackendProbeState.NotReady,
                _ => BackendProbeState.UnexpectedResponse
            };

            logger.LogWarning("Backend readiness probe returned HTTP {StatusCode}, correlation {CorrelationId}", status, correlationId);
            string description = state switch
            {
                BackendProbeState.AuthenticationRequired => "Сервер требует авторизацию; клиентская сессия ещё не настроена.",
                BackendProbeState.MissingEndpoint => "Сервер ответил 404: маршрут /health/ready отсутствует.",
                BackendProbeState.NotReady => "HTTP сервер ответил, но сообщает о неготовности.",
                _ => "Сервер вернул неожиданный HTTP статус."
            };
            if (!string.IsNullOrEmpty(problem))
            {
                description += $" Причина: {problem}.";
            }

            return new BackendProbeResult(state, checkedAt, status, description, correlationId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Backend readiness probe timed out");
            return new BackendProbeResult(BackendProbeState.TimedOut, DateTimeOffset.UtcNow, null,
                "Время ожидания ответа API истекло.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Backend readiness probe could not connect");
            return new BackendProbeResult(BackendProbeState.Offline, DateTimeOffset.UtcNow, exception.StatusCode.HasValue ? (int)exception.StatusCode.Value : null,
                "Не удалось установить соединение с API. Проверьте адрес, HTTPS и запуск сервера.");
        }
        catch (IOException exception)
        {
            logger.LogWarning(exception, "Backend readiness probe failed while reading response");
            return new BackendProbeResult(BackendProbeState.Offline, DateTimeOffset.UtcNow, null,
                "Соединение с API оборвалось при получении ответа.");
        }
    }
}
