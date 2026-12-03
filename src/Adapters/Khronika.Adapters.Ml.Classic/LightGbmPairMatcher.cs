using System.Collections.Concurrent;
using Khronika.Application.Ports;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers.LightGbm;

namespace Khronika.Adapters.Ml.Classic;

internal sealed class PairRow
{
    [VectorType(13)] public float[] Features { get; set; } = [];
    public bool Label { get; set; }
}

internal sealed class PairPrediction
{
    public float Probability { get; set; }
}

public sealed class MatcherModelPaths(string directory)
{
    public string Directory { get; } = directory;
    public string For(string embedderId) => Path.Combine(Directory, $"matcher-lightgbm-{embedderId}.zip");
}

/// <summary>
/// B3: навчений класифікатор пар (ML.NET LightGBM) на ознаках EventMatchFeatures.
/// Окрема модель для кожного представлення (ознаки cos_* мають різні шкали).
/// </summary>
public sealed class LightGbmPairMatcher(MatcherModelPaths paths, IThresholdStore thresholds) : IEventMatcher
{
    private readonly MLContext _ml = new(seed: 42);
    private readonly ConcurrentDictionary<string, Lazy<Engine?>> _engines = new();

    public string Id => "lightgbm-pair-v1";
    public string DisplayName => "B3 · Навчений класифікатор";

    public bool IsAvailableFor(string embedderId) => Get(embedderId) is not null;

    public double Score(EventMatchFeatures f, string embedderId)
    {
        var engine = Get(embedderId) ?? throw new InvalidOperationException($"No matcher model for '{embedderId}'.");
        return engine.Predict(f.ToVector());
    }

    public double ThresholdFor(string embedderId) => thresholds.Get($"{Id}/{embedderId}", 0.5);

    /// <summary>Скинути кеш після навчання нової моделі.</summary>
    public void Reload(string embedderId) => _engines.TryRemove(embedderId, out _);

    private Engine? Get(string embedderId) =>
        _engines.GetOrAdd(embedderId, id => new Lazy<Engine?>(() =>
        {
            var path = paths.For(id);
            if (!File.Exists(path)) return null;
            var model = _ml.Model.Load(path, out _);
            return new Engine(_ml.Model.CreatePredictionEngine<PairRow, PairPrediction>(model));
        })).Value;

    private sealed class Engine(PredictionEngine<PairRow, PairPrediction> engine)
    {
        private readonly object _sync = new();
        public double Predict(float[] features)
        {
            lock (_sync) return engine.Predict(new PairRow { Features = features }).Probability;
        }
    }
}

public sealed class LightGbmMatcherTrainer : IMatcherTrainer
{
    public MatcherTrainingReport Train(IReadOnlyList<(EventMatchFeatures Features, bool SameEvent)> samples, string outputPath, int seed)
    {
        var ml = new MLContext(seed);
        var rows = samples.Select(s => new PairRow { Features = s.Features.ToVector(), Label = s.SameEvent }).ToList();
        var data = ml.Data.LoadFromEnumerable(rows);
        var split = ml.Data.TrainTestSplit(data, testFraction: 0.2, seed: seed);

        var trainer = ml.BinaryClassification.Trainers.LightGbm(new LightGbmBinaryTrainer.Options
        {
            LabelColumnName = nameof(PairRow.Label),
            FeatureColumnName = nameof(PairRow.Features),
            NumberOfIterations = 200,
            NumberOfLeaves = 15,
            MinimumExampleCountPerLeaf = 10,
            LearningRate = 0.08,
            Seed = seed,
            Verbose = false,
            Silent = true,
        });

        var model = trainer.Fit(split.TrainSet);
        var trainAuc = ml.BinaryClassification.Evaluate(model.Transform(split.TrainSet)).AreaUnderRocCurve;
        var valScored = model.Transform(split.TestSet);
        var val = ml.BinaryClassification.Evaluate(valScored);

        // Поріг — максимум F1 на валідації.
        var probs = ml.Data.CreateEnumerable<ScoredRow>(valScored, reuseRowObject: false).ToList();
        var (bestThreshold, bestF1) = Enumerable.Range(5, 91).Select(i => i / 100.0)
            .Select(t => (t, f1: F1(probs, t)))
            .MaxBy(x => x.f1);

        var weights = default(VBuffer<float>);
        model.Model.SubModel.GetFeatureWeights(ref weights);
        var dense = weights.DenseValues().ToArray();
        var sum = Math.Max(1e-9, dense.Sum());
        var importance = EventMatchFeatures.Names
            .Select((name, i) => new FeatureWeight(name, i < dense.Length ? dense[i] / sum : 0.0))
            .OrderByDescending(x => x.Importance)
            .ToList();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        ml.Model.Save(model, data.Schema, outputPath);

        return new MatcherTrainingReport(rows.Count, rows.Count(r => r.Label), trainAuc, val.AreaUnderRocCurve, bestF1, bestThreshold, importance);
    }

    private static double F1(List<ScoredRow> rows, double threshold)
    {
        int tp = 0, fp = 0, fn = 0;
        foreach (var r in rows)
        {
            var pred = r.Probability >= threshold;
            if (pred && r.Label) tp++;
            else if (pred) fp++;
            else if (r.Label) fn++;
        }
        return tp == 0 ? 0 : 2.0 * tp / (2 * tp + fp + fn);
    }

    private sealed class ScoredRow
    {
        public bool Label { get; set; }
        public float Probability { get; set; }
    }
}
