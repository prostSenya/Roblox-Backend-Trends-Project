using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Worker;

/// <summary>
/// Selection is entirely local: explicitly provided phrases plus a small number of terms
/// derived from already retained discovery metadata. No provider requests are made here.
/// </summary>
public static class DiscoveryOneShotQueryBatch
{
	public const int MaximumQueries = 3;
	private static readonly Regex s_whitespace = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	public static async Task<IReadOnlyList<OneShotSearchQuery>> SelectAsync(
		IConfiguration configuration, DiscoveryQueryGenerator generator, CancellationToken cancellationToken)
	{
		var queries = new List<OneShotSearchQuery>(MaximumQueries);
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string? single = configuration["Worker:DiscoveryOnce:SearchQuery"];
		if (single is not null)
		{
			AddManual(single);
		}

		string? rawList = configuration["Worker:DiscoveryOnce:SearchQueries"];
		if (rawList is not null)
		{
			foreach (string item in rawList.Split(';'))
			{
				if (string.IsNullOrWhiteSpace(item))
				{
					throw new InvalidOperationException("SearchQueries contains an empty phrase.");
				}
				AddManual(item);
			}
		}

		string? rawGenerated = configuration["Worker:DiscoveryOnce:GeneratedSearchQueries"];
		if (rawGenerated is not null && (!int.TryParse(rawGenerated, out int requested) || requested is < 0 or > MaximumQueries))
		{
			throw new InvalidOperationException("GeneratedSearchQueries must be between 0 and 3.");
		}
		int generated = rawGenerated is null ? 0 : int.Parse(rawGenerated);
		if (generated > MaximumQueries - queries.Count)
		{
			throw new InvalidOperationException("At most three combined manual/generated Search queries are allowed.");
		}
		if (generated > 0)
		{
			// Request a few extra candidates to permit overlap with manual terms; never
			// exceed the existing query generator's fixed, offline bounded contract.
			DiscoveryQueryGeneration candidates = await generator.GenerateAsync(MaximumQueries, cancellationToken);
			foreach (GeneratedDiscoveryQuery term in candidates.Queries)
			{
				if (term.Query.Any(char.IsControl)) continue;
				string normalized = Normalize(term.Query);
				if (normalized.Length is < 1 or > 128 || !seen.Add(normalized)) continue;
				queries.Add(new OneShotSearchQuery(normalized, term.Key, term.GeneratorVersion,
					JsonSerializer.Serialize(new
					{
						term.Method, term.Language, term.Lineage, term.AdditionalOriginsOmitted
					})));
				if (--generated == 0) break;
			}
		}
		return queries;

		void AddManual(string phrase)
		{
			if (phrase.Any(char.IsControl))
				throw new InvalidOperationException("Search query must not contain control characters.");
			string normalized = Normalize(phrase);
			if (normalized.Length is < 1 or > 128 || normalized.Any(char.IsControl))
			{
				throw new InvalidOperationException("Each Search query must have 1..128 non-control characters.");
			}
			if (!seen.Add(normalized)) return;
			if (queries.Count == MaximumQueries)
			{
				throw new InvalidOperationException("At most three combined manual/generated Search queries are allowed.");
			}
			queries.Add(new OneShotSearchQuery(normalized, Hash(normalized.ToUpperInvariant()),
				"task58-manual-batch-v1", "{\"Method\":\"manual\"}"));
		}
	}

	private static string Normalize(string value) =>
		s_whitespace.Replace(value.Normalize(NormalizationForm.FormKC), " ").Trim();

	private static string Hash(string value) =>
		Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

public sealed record OneShotSearchQuery(string Query, string Key, string GeneratorVersion, string PathJson);
