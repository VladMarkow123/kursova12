using System.Text;
using System.Text.Json;

namespace Khronika.Adapters.Ml.Onnx;

/// <summary>
/// SentencePiece Unigram-токенізатор за HuggingFace tokenizer.json (XLM-RoBERTa / multilingual-e5).
/// Нормалізація NFKC + Metaspace («▁» замість пробілу, префікс), сегментація — алгоритм Вітербі
/// за log-ймовірностями словника. Id вже містять зсув fairseq (як у tokenizer.json).
/// </summary>
public sealed class UnigramTokenizer
{
    private const char Metaspace = '▁';
    private readonly Dictionary<string, (int Id, double Score)> _vocab;
    private readonly int _maxPieceLength;
    private readonly double _unkPenalty;

    public int BosId { get; }
    public int EosId { get; }
    public int PadId { get; }
    public int UnkId { get; }

    private UnigramTokenizer(Dictionary<string, (int, double)> vocab, int bos, int eos, int pad, int unk)
    {
        _vocab = vocab;
        _maxPieceLength = vocab.Keys.Max(k => k.Length);
        _unkPenalty = vocab.Values.Min(v => v.Item2) - 10;
        (BosId, EosId, PadId, UnkId) = (bos, eos, pad, unk);
    }

    public static UnigramTokenizer FromTokenizerJson(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var model = doc.RootElement.GetProperty("model");
        if (model.GetProperty("type").GetString() != "Unigram")
            throw new NotSupportedException("Only Unigram tokenizer.json is supported.");

        var vocab = new Dictionary<string, (int, double)>(StringComparer.Ordinal);
        var id = 0;
        foreach (var entry in model.GetProperty("vocab").EnumerateArray())
        {
            var piece = entry[0].GetString()!;
            vocab.TryAdd(piece, (id, entry[1].GetDouble()));
            id++;
        }

        int Special(string token, int fallback) => vocab.TryGetValue(token, out var v) ? v.Item1 : fallback;
        var unk = model.TryGetProperty("unk_id", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : Special("<unk>", 3);
        return new UnigramTokenizer(vocab, Special("<s>", 0), Special("</s>", 2), Special("<pad>", 1), unk);
    }

    /// <summary>Ids з &lt;s&gt; … &lt;/s&gt;, обрізані до maxLength.</summary>
    public int[] Encode(string text, int maxLength = 128)
    {
        // Як нормалізатор XLM-R у HF: NFKC, послідовні пробіли → один, краї НЕ обрізаються
        // (кінцевий пробіл стає окремим токеном «▁» — це перевіряє тест паритету).
        var collapsed = text.Normalize(NormalizationForm.FormKC);
        while (collapsed.Contains("  ", StringComparison.Ordinal)) collapsed = collapsed.Replace("  ", " ", StringComparison.Ordinal);
        var normalized = Metaspace + collapsed.Replace(' ', Metaspace);

        var ids = new List<int>(maxLength) { BosId };
        foreach (var id in Viterbi(normalized))
        {
            if (ids.Count >= maxLength - 1) break;
            ids.Add(id);
        }
        ids.Add(EosId);
        return ids.ToArray();
    }

    private List<int> Viterbi(string s)
    {
        var n = s.Length;
        var best = new double[n + 1];
        var back = new (int Start, int Id)[n + 1];
        Array.Fill(best, double.NegativeInfinity);
        best[0] = 0;

        for (var end = 1; end <= n; end++)
        {
            for (var len = 1; len <= Math.Min(_maxPieceLength, end); len++)
            {
                var start = end - len;
                if (double.IsNegativeInfinity(best[start])) continue;
                if (_vocab.TryGetValue(s.Substring(start, len), out var piece))
                {
                    var score = best[start] + piece.Score;
                    if (score > best[end]) { best[end] = score; back[end] = (start, piece.Id); }
                }
            }
            // невідомий символ — окремий <unk> зі штрафом
            if (double.IsNegativeInfinity(best[end]) && !double.IsNegativeInfinity(best[end - 1]))
            {
                best[end] = best[end - 1] + _unkPenalty;
                back[end] = (end - 1, UnkId);
            }
        }

        var result = new List<int>();
        for (var pos = n; pos > 0; pos = back[pos].Start) result.Add(back[pos].Id);
        result.Reverse();
        // послідовні <unk> зливаються в один (як у sentencepiece)
        return result.Where((id, i) => !(id == UnkId && i > 0 && result[i - 1] == UnkId)).ToList();
    }
}
