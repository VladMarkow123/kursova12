using System.Text.Json;
using Khronika.Adapters.Ml.Onnx;
using Khronika.Domain;

namespace Khronika.Adapters.Tests;

/// <summary>
/// Паритет Python ↔ .NET (docs/06 §6.1, ADR-015): ids токенізатора мають збігатися на 100%,
/// ембедінги тієї самої ONNX-моделі — cosine ≥ 0.999. Еталон: ml/parity_reference.py.
/// Перевіряються готова модель (A2) і донавчена (A3). Потрібна завантажена модель (data/models/&lt;id&gt;);
/// без неї тест не має що перевіряти.
/// </summary>
[Trait("Category", "Model")]
public class E5ParityTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Khronika.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static string ModelDir(string id) => Path.Combine(Root(), "data", "models", id);
    private static string Reference(string id) => Path.Combine(Root(), "data", "parity", id + ".json");

    private static bool Available(string id) => File.Exists(Path.Combine(ModelDir(id), "model.onnx")) && File.Exists(Reference(id));

    private static IEnumerable<(string Text, int[] Ids, float[] Embedding)> Rows(string id)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Reference(id)));
        return doc.RootElement.GetProperty("rows").EnumerateArray()
            .Select(r => (r.GetProperty("text").GetString()!,
                          r.GetProperty("ids").EnumerateArray().Select(x => x.GetInt32()).ToArray(),
                          r.GetProperty("embedding").EnumerateArray().Select(x => x.GetSingle()).ToArray()))
            .ToList();
    }

    [Theory]
    [InlineData("e5-small-int8")]
    [InlineData("e5-uk-news-ft-v1")]
    public void Tokenizer_ids_match_python_exactly(string id)
    {
        if (!Available(id)) return;
        using var e5 = new E5OnnxEmbedder(id, id, ModelDir(id));
        var mismatches = Rows(id)
            .Select(r => (r.Text, Expected: r.Ids, Actual: e5.Tokenize(r.Text)))
            .Where(x => !x.Expected.SequenceEqual(x.Actual))
            .Select(x => $"«{x.Text[..Math.Min(40, x.Text.Length)]}»: py=[{string.Join(",", x.Expected.Take(12))}…] net=[{string.Join(",", x.Actual.Take(12))}…]")
            .ToList();
        mismatches.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("e5-small-int8")]
    [InlineData("e5-uk-news-ft-v1")]
    public async Task Embeddings_match_python_onnx(string id)
    {
        if (!Available(id)) return;
        using var e5 = new E5OnnxEmbedder(id, id, ModelDir(id));
        foreach (var (text, _, expected) in Rows(id))
        {
            var actual = (await e5.EmbedAsync([text], CancellationToken.None))[0];
            VectorMath.Cosine(actual, expected).ShouldBeGreaterThan(0.999f, text);
        }
    }

    [Theory]
    [InlineData("e5-small-int8")]
    [InlineData("e5-uk-news-ft-v1")]
    public async Task Meaning_beats_wording(string id)
    {
        if (!Available(id)) return;
        using var e5 = new E5OnnxEmbedder(id, id, ModelDir(id));
        var v = await e5.EmbedAsync(
        [
            "Укренерго запровадило графіки відключень світла",
            "Завтра в областях діятимуть погодинні знеструмлення",
            "Шахтар переміг у Лізі конференцій",
        ], CancellationToken.None);
        VectorMath.Cosine(v[0], v[1]).ShouldBeGreaterThan(VectorMath.Cosine(v[0], v[2]));
    }
}
