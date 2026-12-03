using Khronika.Application.Ports;
using Khronika.Domain.Text;

namespace Khronika.Adapters.Ml.Classic;

/// <summary>
/// A1: TF-IDF зі стемінгом, уніграми + біграми, sublinear tf, словник — до 4096 термінів за df
/// (лише терміни щонайменше з двох статей; на межі ліміту слова мають перевагу над біграмами).
/// Залежить від корпусу: PrepareAsync будує словник (тому результати не кешуються).
/// </summary>
public sealed class TfIdfEmbedder : ITextEmbedder
{
    public const int MaxFeatures = 4096;
    public const int MinCorpusForDfFilter = 50;
    private readonly object _sync = new();
    private Dictionary<string, int> _vocab = new(StringComparer.Ordinal);
    private double[] _idf = [];

    public string Id => "tfidf-v1";
    public string DisplayName => "A1 · TF-IDF";
    public bool IsAvailable => true;

    public Task PrepareAsync(IReadOnlyList<string> corpus, CancellationToken ct)
    {
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var doc in corpus)
            foreach (var t in Features(doc).Distinct())
                df[t] = df.GetValueOrDefault(t) + 1;

        var n = corpus.Count;
        // Термін з однієї статті не робить схожими жодні дві статті, лише розмиває вектор (менший cosine).
        // На крихітних корпусах (тести, кілька статей) інакше словник порожній.
        var minDf = n >= MinCorpusForDfFilter ? 2 : 1;
        var chosen = df.Where(kv => kv.Value >= minDf && kv.Value <= Math.Max(2, n * 0.5))
            // При рівній частоті на межі ліміту — спершу слова: біграма дублює свої слова,
            // а відкидати за алфавітом означало б випадково губити «мирний», «японії».
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key.Contains('_') ? 1 : 0)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(MaxFeatures)
            .Select(kv => kv.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

        var vocab = chosen.Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i, StringComparer.Ordinal);
        var idf = chosen.Select(t => Math.Log((1.0 + n) / (1.0 + df[t])) + 1.0).ToArray();
        lock (_sync) { _vocab = vocab; _idf = idf; }
        return Task.CompletedTask;
    }

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        Dictionary<string, int> vocab;
        double[] idf;
        lock (_sync) { vocab = _vocab; idf = _idf; }
        if (vocab.Count == 0) throw new InvalidOperationException("TF-IDF vocabulary is empty: call PrepareAsync first.");

        var result = texts.Select(text =>
        {
            var v = new float[vocab.Count];
            foreach (var g in Features(text).GroupBy(t => t))
                if (vocab.TryGetValue(g.Key, out var idx))
                    v[idx] = (float)((1 + Math.Log(g.Count())) * idf[idx]);
            return v;
        }).ToArray();
        return Task.FromResult(result);
    }

    internal static IEnumerable<string> Features(string text)
    {
        var terms = TextNormalizer.Terms(text);
        for (var i = 0; i < terms.Count; i++)
        {
            yield return terms[i];
            if (i + 1 < terms.Count) yield return terms[i] + "_" + terms[i + 1];
        }
    }
}
