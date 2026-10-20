using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Retained, actually observed game metadata: not fabricated keywords or current titles.</summary>
public sealed record DiscoveryQuerySeed(long UniverseId, string Title, string? Genre,
	string OriginKey, DateTime FetchedAtUtc, DateTime ExpiresAtUtc, string SourceId,
	string? ArrivedByQuery = null);

public sealed record DiscoveryQueryLineage(long UniverseId, string OriginKey, DateTime FetchedAtUtc,
	DateTime ExpiresAtUtc, string SourceId);

public sealed record GeneratedDiscoveryQuery(string Query, string Key, string GeneratorVersion,
	string? Language, string Method, IReadOnlyList<DiscoveryQueryLineage> Lineage,
	int AdditionalOriginsOmitted);

public sealed record DiscoveryQueryGeneration(string Status, int SeedsRead,
	IReadOnlyList<GeneratedDiscoveryQuery> Queries, bool Truncated);

public interface IDiscoveryQuerySeedSource
{
	Task<IReadOnlyList<DiscoveryQuerySeed>> ReadRetainedSeedsAsync(int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Versioned deterministic heuristic. Unicode-aware; language intentionally unknown unless the
/// source provides it. A query is a candidate, never evidence of Roblox Search support.
/// </summary>
public sealed class DiscoveryQueryGenerator(IDiscoveryQuerySeedSource seeds)
{
	public const string Version = "observed-title-terms-v1";
	private const int MaxSeeds = 500;
	private const int MaxQueries = 100;
	private const int MaxPerGame = 4;
	private const int MaxLineage = 8;
	private static readonly Regex s_space = new(@"[^\p{L}\p{Nd}]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
	private static readonly HashSet<string> s_noise = new(StringComparer.Ordinal)
	{
		"roblox", "game", "games", "new", "update", "updated", "beta", "alpha", "free", "official", "2026", "2025", "play"
	};

	public async Task<DiscoveryQueryGeneration> GenerateAsync(int maximumQueries, CancellationToken cancellationToken)
	{
		if (maximumQueries is < 1 or > MaxQueries) throw new ArgumentOutOfRangeException(nameof(maximumQueries));
		var observations = await seeds.ReadRetainedSeedsAsync(MaxSeeds, cancellationToken);
		if (observations.Count > MaxSeeds) throw new InvalidOperationException("Seed provider violated its bounded contract.");
		if (observations.Count == 0)
			return new("no_retained_metadata", 0, [], false);
		var candidates = new Dictionary<string, MutableQuery>(StringComparer.Ordinal);
		foreach (DiscoveryQuerySeed seed in observations.OrderByDescending(x => x.FetchedAtUtc).ThenBy(x => x.UniverseId))
		{
			if (seed.UniverseId <= 0 || seed.ExpiresAtUtc <= DateTime.UtcNow
				|| seed.FetchedAtUtc.Kind != DateTimeKind.Utc || seed.ExpiresAtUtc.Kind != DateTimeKind.Utc
				|| seed.OriginKey.Length != 64 || string.IsNullOrWhiteSpace(seed.Title)) continue;
			var terms = BuildTerms(seed.Title, seed.Genre);
			string prior = Normalize(seed.ArrivedByQuery ?? "");
			foreach (var (term, method) in terms.Take(MaxPerGame))
			{
				if (term == prior) continue; // immediate term -> game -> same term cycle
				string key = Sha256($"{Version}\n{term}");
				if (!candidates.TryGetValue(key, out MutableQuery? candidate))
				{
					candidate = new MutableQuery(term, key, method);
					candidates.Add(key, candidate);
				}
				candidate.Add(new DiscoveryQueryLineage(seed.UniverseId, seed.OriginKey,
					seed.FetchedAtUtc, seed.ExpiresAtUtc, seed.SourceId), MaxLineage);
			}
		}
		var chosen = candidates.Values
			.OrderByDescending(x => x.Lineage.Count + x.Omitted)
			.ThenBy(x => x.Text, StringComparer.Ordinal)
			.Take(maximumQueries)
			.Select(x => new GeneratedDiscoveryQuery(x.Text, x.Key, Version, null, x.Method,
				x.Lineage.ToArray(), x.Omitted)).ToArray();
		return new(candidates.Count == 0 ? "no_valid_terms" : candidates.Count > maximumQueries ? "bounded" : "ready", observations.Count,
			chosen, candidates.Count > maximumQueries);
	}

	private static List<(string Term, string Method)> BuildTerms(string title, string? genre)
	{
		var tokens = Normalize(title).Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Where(word => word.Length is >= 3 and <= 28 && !s_noise.Contains(word))
			.Take(8).ToArray();
		var result = new List<(string, string)>();
		if (tokens.Length == 0) return result;
		if (tokens.Length >= 2) result.Add((string.Join(' ', tokens.Take(3)), "title_phrase"));
		foreach (string term in tokens.Distinct(StringComparer.Ordinal).Take(2))
			result.Add((term, "title_token"));
		string normalizedGenre = Normalize(genre ?? "");
		if (normalizedGenre.Length is >= 3 and <= 24 && !s_noise.Contains(normalizedGenre))
			result.Add(($"{tokens[0]} {normalizedGenre}", "title_genre"));
		return result.DistinctBy(entry => entry.Item1, StringComparer.Ordinal).ToList();
	}

	private static string Normalize(string text) =>
		Regex.Replace(s_space.Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), " "), @"\s+", " ").Trim();

	private static string Sha256(string text) =>
		Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

	private sealed class MutableQuery(string text, string key, string method)
	{
		public string Text { get; } = text;
		public string Key { get; } = key;
		public string Method { get; } = method;
		public List<DiscoveryQueryLineage> Lineage { get; } = [];
		public int Omitted { get; private set; }

		public void Add(DiscoveryQueryLineage origin, int maximum)
		{
			if (Lineage.Any(existing => existing.OriginKey == origin.OriginKey)) return;
			if (Lineage.Count < maximum) Lineage.Add(origin);
			else Omitted++;
		}
	}
}
