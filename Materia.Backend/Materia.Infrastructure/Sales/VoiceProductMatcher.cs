using System.Text;
using FuzzySharp;
using Materia.Application.Contracts.Inventory;
using Materia.Application.Contracts.Sales;

namespace Materia.Infrastructure.Sales;

/// <summary>
/// Resolves a spoken product phrase against the catalog.
///
/// A cashier almost never says the catalog name verbatim — they say "semen tiga roda" for
/// "Semen Tiga Roda 50kg", or "cat tembok putih" for "Cat Tembok Avitex Putih 5L". Scoring is
/// layered, strongest signal first:
///
///   1. Exact identifiers (barcode / SKU / name)  → 100
///   2. Learned alias                             → 100  (covers synonyms sharing no letters,
///                                                        e.g. "plywood" → "Triplek")
///   3. Fuzzy similarity                          → 0-99 (typos, partial phrases, word order)
///
/// Everything runs in-process against the cached catalog: no network call and no embeddings.
/// Candidates below <see cref="VoiceMatchConfidence.Floor"/> are dropped rather than shown as
/// noise — the cashier is better served by "not found" than by a confident wrong guess.
/// </summary>
public class VoiceProductMatcher(IProductSearchCache catalog) : IVoiceProductMatcher
{
    /// <summary>Matches the cap used when the catalog is loaded into the cache.</summary>
    private const int CatalogLimit = 1000;

    /// <summary>
    /// Partial matching is generous by design, so it is capped below the exact-match score.
    /// A substring hit must never outrank a real barcode or alias.
    /// </summary>
    private const int PartialCeiling = 95;

    /// <summary>Below this length a partial match is more likely noise than signal.</summary>
    private const int MinLengthForPartial = 4;

    // A spoken order is several lines, each matched separately, but they all resolve against
    // the same catalog. This service is registered Scoped, so holding the catalog here reuses
    // it for the whole request and drops the repeated Redis fetch + JSON parse per line.
    private IReadOnlyList<ProductSearchResult>? _catalog;
    private Dictionary<string, double>? _idf;

    public async Task<IReadOnlyList<VoiceMatchCandidate>> MatchAsync(
        string spokenName, int limit = 5, CancellationToken ct = default)
    {
        var query = Normalize(spokenName);
        if (query.Length == 0) return [];

        var products = _catalog ??= await catalog.SearchAsync(string.Empty, CatalogLimit, ct);
        if (products.Count == 0) return [];

        var idf = _idf ??= BuildInverseDocumentFrequency(products);
        var queryTokens = Tokenize(query);

        return products
            .Select(p => Score(p, query, queryTokens, idf))
            .Where(c => c.Score >= VoiceMatchConfidence.Floor)
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Name.Length)   // prefer the more specific (shorter) name on a tie
            .Take(limit)
            .ToList();
    }

    // ── Scoring ───────────────────────────────────────────────────────────────

    private static VoiceMatchCandidate Score(
        ProductSearchResult p,
        string query,
        IReadOnlyList<string> queryTokens,
        IReadOnlyDictionary<string, double> idf)
    {
        var name = Normalize(p.Name);

        // 1. Exact identifiers — an unambiguous hit, nothing should outrank these.
        if (p.Barcode is not null && Matches(p.Barcode, query)) return Candidate(p, 100, "barcode");
        if (Matches(p.Sku, query)) return Candidate(p, 100, "sku");
        if (name == query) return Candidate(p, 100, "name");

        // 2. Learned alias — the only layer that can bridge synonyms with no shared letters.
        if ((p.Aliases ?? []).Any(a => Normalize(a) == query)) return Candidate(p, 100, "alias");

        // 3. Fuzzy. TokenSet ignores word order and extra words; Partial catches a spoken
        //    phrase that is a fragment of the full catalog name.
        var tokenSet = Fuzz.TokenSetRatio(query, name);
        var partial = query.Length >= MinLengthForPartial
            ? Math.Min(Fuzz.PartialRatio(query, name), PartialCeiling)
            : 0;

        // An alias is also worth fuzzy-matching — a near-miss on a learned phrase still helps.
        var aliasFuzzy = (p.Aliases ?? [])
            .Select(a => Fuzz.TokenSetRatio(query, Normalize(a)))
            .DefaultIfEmpty(0)
            .Max();

        var best = Math.Max(tokenSet, Math.Max(partial, aliasFuzzy));

        // Tie-break on how informative the shared words are: "putih" distinguishes two
        // otherwise identical paints, while "cat" is shared by half the catalog.
        var score = Math.Clamp(best + RarityBonus(queryTokens, name, idf), 0, 99);
        return Candidate(p, score, "fuzzy");
    }

    private static VoiceMatchCandidate Candidate(ProductSearchResult p, int score, string strategy)
        => new(p.Id, p.Name, p.Sku, p.BaseUnit, p.SalePrice, p.Barcode, score, strategy);

    private static bool Matches(string identifier, string query)
        => string.Equals(Normalize(identifier), query, StringComparison.Ordinal);

    /// <summary>
    /// Nudges a candidate up when the query words it shares are rare across the catalog, and
    /// down when they are generic. Deliberately small — it settles ties, it does not decide.
    /// </summary>
    private static int RarityBonus(
        IReadOnlyList<string> queryTokens,
        string name,
        IReadOnlyDictionary<string, double> idf)
    {
        if (queryTokens.Count == 0) return 0;

        var nameTokens = Tokenize(name).ToHashSet(StringComparer.Ordinal);

        var available = queryTokens.Sum(t => idf.GetValueOrDefault(t, 0d));
        if (available <= 0) return 0;

        var captured = queryTokens.Where(nameTokens.Contains)
                                  .Sum(t => idf.GetValueOrDefault(t, 0d));

        // captured/available is 0..1; map to roughly -3..+6 so it never flips a clear winner.
        return (int)Math.Round(captured / available * 9d) - 3;
    }

    private static Dictionary<string, double> BuildInverseDocumentFrequency(
        IReadOnlyList<ProductSearchResult> products)
    {
        var documentFrequency = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in products)
            foreach (var token in Tokenize(Normalize(p.Name)).Distinct(StringComparer.Ordinal))
                documentFrequency[token] = documentFrequency.GetValueOrDefault(token) + 1;

        var total = (double)products.Count;
        return documentFrequency.ToDictionary(
            kv => kv.Key,
            kv => Math.Log(total / kv.Value),
            StringComparer.Ordinal);
    }

    // ── Text handling ─────────────────────────────────────────────────────────

    /// <summary>
    /// Lowercases, drops punctuation, and collapses whitespace so that "Semen, Tiga-Roda."
    /// and "semen tiga roda" compare equal. Applied to both sides of every comparison.
    /// </summary>
    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var sb = new StringBuilder(value.Length);
        var lastWasSpace = true;   // leading whitespace is skipped

        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string[] Tokenize(string normalized)
        => normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
