using System.Text.Json;
using Khronika.Application.Ports;

namespace Khronika.Adapters.Ml.Classic;

/// <summary>Сімейство представлення для порогів за замовчуванням: шкали схожості TF-IDF і e5 дуже різні.</summary>
internal static class EmbedderFamily
{
    public static bool IsTfIdf(string embedderId) => embedderId.StartsWith("tfidf", StringComparison.Ordinal);
}

/// <summary>B1: фіксований поріг косинусної схожості з центроїдом (як у «Хроніці» 2025).</summary>
public sealed class CosineThresholdMatcher(IThresholdStore thresholds) : IEventMatcher
{
    public string Id => "cosine-threshold";
    public string DisplayName => "B1 · Поріг cosine";
    public bool IsAvailableFor(string embedderId) => true;

    public double Score(EventMatchFeatures f, string embedderId) => f.CosCentroid;

    public double ThresholdFor(string embedderId) =>
        thresholds.Get($"{Id}/{embedderId}", EmbedderFamily.IsTfIdf(embedderId) ? 0.30 : 0.86);
}

/// <summary>B2: поріг росте з часом: τ(Δt) = τ₀ + α·ln(1 + Δt/1год). Score = cos − α·ln(1+Δt).</summary>
public sealed class CosineTimeDecayMatcher(IThresholdStore thresholds) : IEventMatcher
{
    public string Id => "cosine-time-decay";
    public string DisplayName => "B2 · Поріг + час";
    public bool IsAvailableFor(string embedderId) => true;

    public double Score(EventMatchFeatures f, string embedderId) =>
        f.CosCentroid - AlphaFor(thresholds, embedderId) * Math.Log(1 + f.HoursToLast);

    /// <summary>Сила штрафу за давність події α (не підбирається в «Лабораторії», задана для кожного представлення).</summary>
    public static double AlphaFor(IThresholdStore thresholds, string embedderId) =>
        thresholds.Get($"{Id_}/{embedderId}/alpha", EmbedderFamily.IsTfIdf(embedderId) ? 0.05 : 0.012);

    private const string Id_ = "cosine-time-decay";

    public double ThresholdFor(string embedderId) =>
        thresholds.Get($"{Id}/{embedderId}", EmbedderFamily.IsTfIdf(embedderId) ? 0.24 : 0.84);
}

/// <summary>Пороги з JSON-файлу (data/models/thresholds.json), які пише Lab.Cli tune.</summary>
public sealed class JsonThresholdStore : IThresholdStore
{
    private readonly string _path;
    private readonly Dictionary<string, double> _values;
    private readonly object _sync = new();

    public JsonThresholdStore(string path)
    {
        _path = path;
        _values = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(path)) ?? []
            : [];
    }

    public double Get(string key, double fallback)
    {
        lock (_sync) return _values.TryGetValue(key, out var v) ? v : fallback;
    }

    public void Set(string key, double value)
    {
        lock (_sync)
        {
            _values[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllText(_path, JsonSerializer.Serialize(
                new SortedDictionary<string, double>(_values, StringComparer.Ordinal),
                new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
