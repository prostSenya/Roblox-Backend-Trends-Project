using System.Net;
using System.Net.Http.Headers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public sealed class GoogleDriveClient(HttpClient httpClient, IOptions<GoogleDriveOptions> options, TimeProvider? timeProvider = null)
{
	private const int MaximumMetadataBytes = 65536;
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web)
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};
	private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

	public async Task<string> GenerateFileIdAsync(CancellationToken cancellationToken)
	{
		using HttpRequestMessage request = CreateRequest(HttpMethod.Get,
			"https://www.googleapis.com/drive/v3/files/generateIds?count=1&space=drive&type=files");
		using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		EnsureSuccess(response);
		using JsonDocument document = await ReadMetadataAsync(response, cancellationToken);
		if (document.RootElement.ValueKind != JsonValueKind.Object ||
			document.RootElement.TryGetProperty("ids", out JsonElement ids) == false || ids.ValueKind != JsonValueKind.Array ||
			ids.GetArrayLength() != 1 || ids[0].ValueKind != JsonValueKind.String || IsValidFileId(ids[0].GetString()) == false)
		{
			throw new JobExecutionException("google_drive_invalid_response");
		}
		return ids[0].GetString()!;
	}

	public async Task<string> UploadAsync(string fileId, ExportFile file, CancellationToken cancellationToken)
	{
		if (IsValidFileId(fileId) == false)
		{
			throw new JobExecutionException("invalid_export_checkpoint");
		}
		using HttpRequestMessage request = CreateRequest(HttpMethod.Post,
			"https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id,webViewLink");
		var metadata = new
		{
			id = fileId,
			name = file.Name,
			mimeType = file.MimeType,
			parents = string.IsNullOrWhiteSpace(options.Value.FolderId) ? null : new[] { options.Value.FolderId }
		};
		var multipart = new MultipartContent("related");
		multipart.Add(new StringContent(JsonSerializer.Serialize(metadata, s_jsonOptions), Encoding.UTF8, "application/json"));
		var media = new ByteArrayContent(file.Content);
		media.Headers.ContentType = new MediaTypeHeaderValue(file.MimeType);
		multipart.Add(media);
		request.Content = multipart;
		using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		if (response.StatusCode == HttpStatusCode.Conflict)
		{
			return await ReadExistingFileAsync(fileId, cancellationToken);
		}
		EnsureSuccess(response);
		using JsonDocument document = await ReadMetadataAsync(response, cancellationToken);
		return ReadFileUrl(document.RootElement, fileId);
	}

	public static bool IsValidFileId(string? fileId) => fileId is { Length: > 0 and <= 256 } &&
		fileId.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

	private async Task<string> ReadExistingFileAsync(string fileId, CancellationToken cancellationToken)
	{
		using HttpRequestMessage request = CreateRequest(HttpMethod.Get,
			$"https://www.googleapis.com/drive/v3/files/{fileId}?fields=id,webViewLink,trashed");
		using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		EnsureSuccess(response);
		using JsonDocument document = await ReadMetadataAsync(response, cancellationToken);
		return ReadFileUrl(document.RootElement, fileId);
	}

	private HttpRequestMessage CreateRequest(HttpMethod method, string endpoint)
	{
		GoogleDriveOptions configured = options.Value;
		if (configured.CredentialsConfigured == false)
		{
			throw new JobExecutionException("google_drive_credentials_not_configured");
		}
		var request = new HttpRequestMessage(method, endpoint);
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configured.AccessToken);
		request.Headers.Accept.ParseAdd("application/json");
		return request;
	}

	private static string ReadFileUrl(JsonElement root, string fileId)
	{
		if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("id", out JsonElement id) == false ||
			id.ValueKind != JsonValueKind.String || id.GetString() != fileId ||
			root.TryGetProperty("trashed", out JsonElement trashed) && trashed.ValueKind == JsonValueKind.True)
		{
			throw new JobExecutionException("google_drive_invalid_response");
		}
		return $"https://drive.google.com/file/d/{fileId}/view";
	}

	private static async Task<JsonDocument> ReadMetadataAsync(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		try
		{
			await response.Content.LoadIntoBufferAsync(MaximumMetadataBytes, cancellationToken);
			await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
			return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
		}
		catch (JsonException)
		{
			throw new JobExecutionException("google_drive_invalid_response");
		}
	}

	private void EnsureSuccess(HttpResponseMessage response)
	{
		HttpStatusCode status = response.StatusCode;
		if ((int)status is >= 200 and < 300)
		{
			return;
		}
		throw status switch
		{
			HttpStatusCode.TooManyRequests => new JobExecutionException("google_drive_rate_limited", true, ReadRetryNotBeforeUtc(response)),
			HttpStatusCode.Unauthorized => new JobExecutionException("google_drive_unauthorized"),
			HttpStatusCode.Forbidden => new JobExecutionException("google_drive_forbidden"),
			_ when (int)status >= 500 => new JobExecutionException("google_drive_unavailable", true, ReadRetryNotBeforeUtc(response)),
			_ => new JobExecutionException("google_drive_request_rejected")
		};
	}

	private DateTime? ReadRetryNotBeforeUtc(HttpResponseMessage response)
	{
		if (!response.Headers.TryGetValues("Retry-After", out IEnumerable<string>? values)) return null;
		string[] headers = values.Take(2).ToArray();
		if (headers.Length != 1) return null;
		string value = headers[0].Trim();
		DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
		if (value.Length > 0 && value.All(char.IsAsciiDigit))
		{
			// Preserve an oversized provider deadline so the worker's one-day budget rejects it.
			// Clamping to that budget would schedule a retry earlier than the provider permits.
			ulong maximumSeconds = (ulong)((DateTime.MaxValue.Ticks - now.Ticks) / TimeSpan.TicksPerSecond);
			if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seconds) || seconds > maximumSeconds)
				return DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
			return now.AddTicks((long)seconds * TimeSpan.TicksPerSecond);
		}
		if (RetryConditionHeaderValue.TryParse(value, out RetryConditionHeaderValue? parsed) && parsed.Date is { } date)
			return date.UtcDateTime > now ? date.UtcDateTime : now;
		return null;
	}
}
