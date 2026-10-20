using System.Net.Http.Headers;
using System.Text.Json;

namespace Roblox.Trends.Desktop.Networking;

// Only extracts safe, bounded diagnostics from an HTTP error; never logs response bodies.
internal static class BackendProblemReader
{
    private const int MaxProblemBytes = 4096;

    public static async Task<string?> ReadMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        MediaTypeHeaderValue? type = response.Content.Headers.ContentType;
        if (type?.MediaType is not ("application/problem+json" or "application/json"))
        {
            return null;
        }

        if (response.Content.Headers.ContentLength > MaxProblemBytes)
        {
            return null;
        }

        try
        {
            using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            byte[] buffer = new byte[MaxProblemBytes + 1];
            int count = 0;
            while (count < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(count), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            if (count == 0 || count > MaxProblemBytes)
            {
                return null;
            }

            using JsonDocument document = JsonDocument.Parse(buffer.AsMemory(0, count));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (document.RootElement.TryGetProperty("title", out JsonElement title) && title.ValueKind == JsonValueKind.String)
            {
                return Sanitize(title.GetString(), 180);
            }
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        return null;
    }

    public static string? CorrelationId(HttpResponseMessage response)
    {
        foreach (string name in new[] { "X-Correlation-ID", "X-Request-ID", "Request-ID" })
        {
            if (response.Headers.TryGetValues(name, out IEnumerable<string>? values))
            {
                return Sanitize(values.FirstOrDefault(), 96);
            }
        }

        return null;
    }

    private static string? Sanitize(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return new string(value.Where(character => !char.IsControl(character)).Take(maxLength).ToArray()).Trim();
    }
}
