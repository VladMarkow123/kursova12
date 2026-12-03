using Khronika.Application.Ports;
using Khronika.Domain;
using Khronika.Domain.Text;

namespace Khronika.Adapters.Dedup;

/// <summary>
/// Склейка передруків (docs/04 §4.2): шингли з k слів → MinHash (128) → LSH (32 смуги × 4 рядки)
/// → підтвердження оцінкою Jaccard ≥ 0.6 у вікні 72 год.
/// </summary>
public sealed class MinHashDuplicateDetector : IDuplicateDetector
{
    public const int Permutations = 128;
    public const int Bands = 32;
    public const int Rows = Permutations / Bands;
    public const double MinJaccard = 0.6;
    public static readonly TimeSpan Window = TimeSpan.FromHours(72);

    private readonly int _shingleSize;
    private readonly (ulong A, ulong B)[] _hashes;
    private readonly Dictionary<(int Band, ulong Key), List<string>> _buckets = new();
    private readonly Dictionary<string, (uint[] Signature, DateTimeOffset At)> _indexed = new();

    public MinHashDuplicateDetector(int shingleSize = 3, int seed = 7)
    {
        _shingleSize = shingleSize;
        var rng = new Random(seed);
        _hashes = Enumerable.Range(0, Permutations)
            .Select(_ => ((ulong)rng.NextInt64(1, long.MaxValue) | 1UL, (ulong)rng.NextInt64(0, long.MaxValue)))
            .ToArray();
    }

    public string? FindDuplicateOf(Article article)
    {
        var sig = Signature(article.AnalysisText);
        if (sig is null) return null;

        string? best = null;
        var bestJ = MinJaccard;
        foreach (var candidate in Candidates(sig))
        {
            var (otherSig, at) = _indexed[candidate];
            if ((article.PublishedAt - at).Duration() > Window) continue;
            var j = Estimate(sig, otherSig);
            if (j >= bestJ) { best = candidate; bestJ = j; }
        }
        return best;
    }

    public void Index(Article article)
    {
        var sig = Signature(article.AnalysisText);
        if (sig is null || _indexed.ContainsKey(article.Id)) return;
        _indexed[article.Id] = (sig, article.PublishedAt);
        for (var b = 0; b < Bands; b++)
        {
            var key = (b, BandKey(sig, b));
            if (!_buckets.TryGetValue(key, out var list)) _buckets[key] = list = [];
            list.Add(article.Id);
        }
    }

    public void Reset()
    {
        _buckets.Clear();
        _indexed.Clear();
    }

    private IEnumerable<string> Candidates(uint[] sig)
    {
        var seen = new HashSet<string>();
        for (var b = 0; b < Bands; b++)
            if (_buckets.TryGetValue((b, BandKey(sig, b)), out var list))
                foreach (var id in list)
                    if (seen.Add(id)) yield return id;
    }

    internal uint[]? Signature(string text)
    {
        var shingles = Shingles(text);
        if (shingles.Count == 0) return null;
        var sig = new uint[Permutations];
        Array.Fill(sig, uint.MaxValue);
        foreach (var s in shingles)
        {
            var x = Fnv1a(s);
            for (var i = 0; i < Permutations; i++)
            {
                var h = (uint)((_hashes[i].A * x + _hashes[i].B) >> 32);
                if (h < sig[i]) sig[i] = h;
            }
        }
        return sig;
    }

    internal HashSet<string> Shingles(string text)
    {
        var words = TextNormalizer.Words(text);
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (words.Count < _shingleSize)
        {
            if (words.Count > 0) set.Add(string.Join(' ', words));
            return set;
        }
        for (var i = 0; i + _shingleSize <= words.Count; i++)
            set.Add(string.Join(' ', words.Skip(i).Take(_shingleSize)));
        return set;
    }

    internal static double Estimate(uint[] a, uint[] b)
    {
        var eq = 0;
        for (var i = 0; i < a.Length; i++) if (a[i] == b[i]) eq++;
        return (double)eq / a.Length;
    }

    private static ulong BandKey(uint[] sig, int band)
    {
        ulong h = 1469598103934665603UL;
        for (var r = 0; r < Rows; r++) h = (h ^ sig[band * Rows + r]) * 1099511628211UL;
        return h;
    }

    private static ulong Fnv1a(string s)
    {
        ulong h = 1469598103934665603UL;
        foreach (var ch in s) h = (h ^ ch) * 1099511628211UL;
        return h;
    }
}
