using Khronika.Application.Ports;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Khronika.Adapters.Ml.Onnx;

/// <summary>
/// A2 / A3: multilingual-e5-small у форматі ONNX (CPU). Каталог моделі: model.onnx + tokenizer.json.
/// Вхід — "query: " + текст (узгоджено з навчанням у ml/), mean pooling за attention mask, L2-нормалізація.
/// A2 і A3 — той самий адаптер з різними каталогами моделей.
/// </summary>
public sealed class E5OnnxEmbedder(string id, string displayName, string modelDirectory) : ITextEmbedder, IDisposable
{
    public const string Prefix = "query: ";
    public const int MaxLength = 128;

    private readonly Lazy<(InferenceSession Session, UnigramTokenizer Tokenizer)> _model = new(() =>
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            // половина ядер (решта — веб-сервер); KHRONIKA_ONNX_THREADS — для замірів під цільовий хост
            IntraOpNumThreads = int.TryParse(Environment.GetEnvironmentVariable("KHRONIKA_ONNX_THREADS"), out var t) && t > 0
                ? t
                : Math.Max(1, Environment.ProcessorCount / 2),
        };
        var session = new InferenceSession(Path.Combine(modelDirectory, "model.onnx"), options);
        var tokenizer = UnigramTokenizer.FromTokenizerJson(Path.Combine(modelDirectory, "tokenizer.json"));
        return (session, tokenizer);
    });

    private readonly object _sync = new();

    public string Id => id;
    public string DisplayName => displayName;
    public string ModelDirectory => modelDirectory;

    public bool IsAvailable =>
        File.Exists(Path.Combine(modelDirectory, "model.onnx")) && File.Exists(Path.Combine(modelDirectory, "tokenizer.json"));

    public int[] Tokenize(string text) => _model.Value.Tokenizer.Encode(Prefix + text, MaxLength);

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return Task.FromResult(Array.Empty<float[]>());
        var (session, tokenizer) = _model.Value;
        var encoded = texts.Select(t => tokenizer.Encode(Prefix + t, MaxLength)).ToList();
        var seq = encoded.Max(e => e.Length);
        var batch = encoded.Count;

        var ids = new DenseTensor<long>([batch, seq]);
        var mask = new DenseTensor<long>([batch, seq]);
        var types = new DenseTensor<long>([batch, seq]);
        for (var b = 0; b < batch; b++)
            for (var i = 0; i < seq; i++)
            {
                var has = i < encoded[b].Length;
                ids[b, i] = has ? encoded[b][i] : tokenizer.PadId;
                mask[b, i] = has ? 1 : 0;
            }

        var inputs = new List<NamedOnnxValue>();
        foreach (var name in session.InputMetadata.Keys)
        {
            inputs.Add(name switch
            {
                "input_ids" => NamedOnnxValue.CreateFromTensor(name, ids),
                "attention_mask" => NamedOnnxValue.CreateFromTensor(name, mask),
                "token_type_ids" => NamedOnnxValue.CreateFromTensor(name, types),
                _ => throw new NotSupportedException($"Unexpected model input '{name}'."),
            });
        }

        float[][] result;
        lock (_sync)
        {
            using var outputs = session.Run(inputs);
            var hidden = outputs.First().AsTensor<float>();      // [batch, seq, dim]
            var dim = hidden.Dimensions[2];
            result = new float[batch][];
            for (var b = 0; b < batch; b++)
            {
                var v = new float[dim];
                var count = 0;
                for (var i = 0; i < seq; i++)
                {
                    if (mask[b, i] == 0) continue;
                    count++;
                    for (var d = 0; d < dim; d++) v[d] += hidden[b, i, d];
                }
                for (var d = 0; d < dim; d++) v[d] /= Math.Max(1, count);
                result[b] = Domain.VectorMath.Normalize(v);
            }
        }
        return Task.FromResult(result);
    }

    public void Dispose()
    {
        if (_model.IsValueCreated) _model.Value.Session.Dispose();
    }
}
