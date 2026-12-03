using HdbscanSharp.Runner;
using Khronika.Application.Ports;
using Khronika.Domain;
using UMAP;

namespace Khronika.Adapters.Clustering;

internal static class Similarity
{
    /// <summary>Матриця косинусних схожостей (вектори нормалізовані).</summary>
    public static float[,] Matrix(IReadOnlyList<float[]> points)
    {
        var n = points.Count;
        var s = new float[n, n];
        for (var i = 0; i < n; i++)
        {
            s[i, i] = 1;
            for (var j = i + 1; j < n; j++) s[i, j] = s[j, i] = VectorMath.Dot(points[i], points[j]);
        }
        return s;
    }

    /// <summary>
    /// Адаптивний поріг: квантиль схожості кожної точки з її найближчим сусідом.
    /// Робить алгоритми незалежними від шкали представлення (TF-IDF ≈ 0.3, e5 ≈ 0.85).
    /// </summary>
    public static double NearestNeighborQuantile(float[,] s, double q)
    {
        var n = s.GetLength(0);
        if (n < 2) return 1;
        var nn = new double[n];
        for (var i = 0; i < n; i++)
        {
            var best = double.MinValue;
            for (var j = 0; j < n; j++) if (i != j && s[i, j] > best) best = s[i, j];
            nn[i] = best;
        }
        Array.Sort(nn);
        return nn[(int)Math.Clamp(Math.Round(q * (n - 1)), 0, n - 1)];
    }

    /// <summary>
    /// Перевірка зв'язності у вихідному просторі: UMAP примусово дає кожній точці k сусідів,
    /// тож HDBSCAN може об'єднати непов'язані події. Член кластера, чия середня схожість з рештою
    /// нижча за адаптивний поріг (квантиль схожостей до найближчого сусіда), стає шумом.
    /// </summary>
    public static int[] EnforceCoherence(IReadOnlyList<float[]> points, int[] labels, double quantile, double factor = 0.9)
    {
        var sim = Matrix(points);
        // Середня схожість з членами завжди нижча за схожість із найближчим сусідом, тому множник < 1.
        var tau = NearestNeighborQuantile(sim, quantile) * factor;
        var result = labels.ToArray();
        for (var pass = 0; pass < 3; pass++)
        {
            var changed = false;
            foreach (var cluster in result.Select((l, i) => (l, i)).Where(x => x.l >= 0).GroupBy(x => x.l).ToList())
            {
                var members = cluster.Select(x => x.i).ToList();
                if (members.Count < 2) continue;
                foreach (var i in members)
                {
                    var mean = members.Where(j => j != i).Average(j => sim[i, j]);
                    if (mean < tau && result[i] >= 0) { result[i] = -1; changed = true; }
                }
            }
            if (!changed) break;
        }
        return EnforceNeighborConsistency(sim, result);
    }

    /// <summary>
    /// Ранговий критерій, незалежний від шкали схожості: у e5 будь-які дві новини схожі на ~0.75–0.8,
    /// тож абсолютні пороги не відсікають «усе про політику». Подія лишається в темі, лише якщо
    /// серед її k найближчих сусідів у всьому корпусі є члени цієї ж теми (≥ 1 для малих тем, ≥ 2 для більших).
    /// </summary>
    public static int[] EnforceNeighborConsistency(float[,] sim, int[] labels, int k = 5)
    {
        var n = labels.Length;
        if (n < 3) return labels;
        var kk = Math.Min(k, n - 1);
        var neighbors = new int[n][];
        for (var i = 0; i < n; i++)
        {
            var row = i;
            neighbors[i] = Enumerable.Range(0, n).Where(j => j != row)
                .OrderByDescending(j => sim[row, j]).Take(kk).ToArray();
        }

        var result = labels.ToArray();
        for (var pass = 0; pass < 3; pass++)
        {
            var changed = false;
            var sizes = result.Where(l => l >= 0).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            for (var i = 0; i < n; i++)
            {
                var label = result[i];
                if (label < 0) continue;
                var required = sizes[label] >= 5 ? 2 : 1;
                var inside = neighbors[i].Count(j => result[j] == label);
                if (inside < required) { result[i] = -1; changed = true; }
            }
            if (!changed) break;
        }
        return result;
    }

    public static int[] SingletonsToNoise(int[] labels)
    {
        var sizes = labels.Where(l => l >= 0).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
        var ids = new Dictionary<int, int>();
        return labels.Select(l => l < 0 || sizes[l] < 2 ? -1 : ids.TryGetValue(l, out var id) ? id : ids[l] = ids.Count).ToArray();
    }
}

/// <summary>
/// C1: жадібна кластеризація з центроїдами «Хроніки» 2025: один прохід у порядку надходження +
/// 2 проходи перепризначення до найближчого центроїда. Поріг — адаптивний (квантиль схожостей до найближчого сусіда).
/// </summary>
public sealed class GreedyCentroidClusterer : ITopicClusterer
{
    public string Id => "greedy-centroid";
    public string DisplayName => "C1 · Жадібна (Хроніка 2025)";

    public int[] Cluster(IReadOnlyList<float[]> points, IReadOnlyList<double> weights, ClusteringOptions options)
    {
        var n = points.Count;
        if (n == 0) return [];
        var sim = Similarity.Matrix(points);
        var tau = Similarity.NearestNeighborQuantile(sim, options.Level == 0 ? 0.35 : 0.6);

        var labels = new int[n];
        var centroids = new List<float[]>();
        var members = new List<List<int>>();
        for (var i = 0; i < n; i++)
        {
            var (best, bestSim) = Nearest(points[i], centroids);
            if (best >= 0 && bestSim >= tau)
            {
                labels[i] = best;
                members[best].Add(i);
                centroids[best] = VectorMath.Centroid(members[best].Select(k => points[k]).ToList());
            }
            else
            {
                labels[i] = centroids.Count;
                centroids.Add(points[i]);
                members.Add([i]);
            }
        }

        for (var pass = 0; pass < 2; pass++)
        {
            var moved = false;
            for (var i = 0; i < n; i++)
            {
                var (best, bestSim) = Nearest(points[i], centroids);
                if (best >= 0 && best != labels[i] && bestSim >= tau && bestSim > VectorMath.Dot(points[i], centroids[labels[i]]))
                {
                    labels[i] = best;
                    moved = true;
                }
            }
            if (!moved) break;
            for (var c = 0; c < centroids.Count; c++)
            {
                var m = Enumerable.Range(0, n).Where(i => labels[i] == c).Select(i => points[i]).ToList();
                if (m.Count > 0) centroids[c] = VectorMath.Centroid(m);
            }
        }
        return Similarity.SingletonsToNoise(labels);
    }

    private static (int Index, float Sim) Nearest(float[] p, List<float[]> centroids)
    {
        var best = -1;
        var bestSim = float.MinValue;
        for (var c = 0; c < centroids.Count; c++)
        {
            var s = VectorMath.Dot(p, centroids[c]);
            if (s > bestSim) { best = c; bestSim = s; }
        }
        return (best, bestSim);
    }
}

/// <summary>
/// C2: UMAP (cosine → 5 вимірів) + HDBSCAN. Для малих наборів (&lt; 30 точок) UMAP пропускається
/// і HDBSCAN працює на косинусній відстані напряму. Шум — мітка -1.
/// </summary>
public sealed class UmapHdbscanClusterer : ITopicClusterer
{
    public const int UmapMinPoints = 12;

    public string Id => "umap-hdbscan";
    public string DisplayName => "C2 · UMAP + HDBSCAN";

    public int[] Cluster(IReadOnlyList<float[]> points, IReadOnlyList<double> weights, ClusteringOptions options)
    {
        var n = points.Count;
        if (n < 3) return Enumerable.Repeat(-1, n).ToArray();

        var minCluster = options.Level == 0 && n >= 200 ? 3 : 2;
        Func<int, int, double> distance;
        if (n >= UmapMinPoints)
        {
            var umap = new Umap(Umap.DistanceFunctions.CosineForNormalizedVectors, new SeededRandom(options.Seed),
                dimensions: 5, numberOfNeighbors: Math.Min(15, n - 1));
            var epochs = umap.InitializeFit(points.ToArray());
            for (var i = 0; i < epochs; i++) umap.Step();
            var emb = umap.GetEmbedding();
            distance = (a, b) =>
            {
                double s = 0;
                for (var k = 0; k < emb[a].Length; k++) { var d = emb[a][k] - emb[b][k]; s += d * d; }
                return Math.Sqrt(s);
            };
        }
        else
        {
            var sim = Similarity.Matrix(points);
            distance = (a, b) => Math.Max(0, 1 - sim[a, b]);
        }

        var result = HdbscanRunner.Run(n, minCluster, minCluster, distance, []);
        // HDBSCAN*: 0 — шум, кластери — додатні мітки.
        var labels = result.Labels.Select(l => l <= 0 ? -1 : l).ToArray();
        return Similarity.SingletonsToNoise(Similarity.EnforceCoherence(points, labels, options.Level == 0 ? 0.35 : 0.5));
    }

    /// <summary>Детермінований генератор для UMAP (відтворюваність експериментів).</summary>
    private sealed class SeededRandom(int seed) : IProvideRandomValues
    {
        private readonly Random _rng = new(seed);
        public bool IsThreadSafe => false;
        public int Next(int minValue, int maxValue) => _rng.Next(minValue, maxValue);
        public float NextFloat() => _rng.NextSingle();
        public void NextFloats(Span<float> buffer)
        {
            for (var i = 0; i < buffer.Length; i++) buffer[i] = _rng.NextSingle();
        }
    }
}

/// <summary>
/// C3: граф k найближчих сусідів (вага = cos, лише ребра вище адаптивного порогу) + Leiden.
/// Роздільність γ тем підбирається для кожного подання (<c>Lab.Cli tune</c>, ключ <see cref="GammaKey"/>);
/// підтеми (Level 1) — на <see cref="SubtopicGammaStep"/> вища.
/// </summary>
public sealed class KnnLeidenClusterer(IThresholdStore? thresholds = null) : ITopicClusterer
{
    public const double DefaultGamma = 1.0;
    public const double SubtopicGammaStep = 0.3;

    public static string GammaKey(string embedderId) => $"knn-leiden/{embedderId}/gamma";

    public string Id => "knn-leiden";
    public string DisplayName => "C3 · kNN-граф + Leiden";

    public int[] Cluster(IReadOnlyList<float[]> points, IReadOnlyList<double> weights, ClusteringOptions options)
    {
        var n = points.Count;
        if (n < 2) return Enumerable.Repeat(-1, n).ToArray();
        var sim = Similarity.Matrix(points);
        var floor = Similarity.NearestNeighborQuantile(sim, options.Level == 0 ? 0.25 : 0.5);
        var k = Math.Min(10, n - 1);

        var graph = new WeightedGraph(n);
        for (var i = 0; i < n; i++)
        {
            var neighbors = Enumerable.Range(0, n).Where(j => j != i)
                .OrderByDescending(j => sim[i, j]).Take(k)
                .Where(j => sim[i, j] >= floor);
            foreach (var j in neighbors) graph.AddEdge(i, j, sim[i, j]);
        }

        var gamma = thresholds?.Get(GammaKey(options.EmbedderId), DefaultGamma) ?? DefaultGamma;
        var labels = Leiden.Run(graph, resolution: options.Level == 0 ? gamma : gamma + SubtopicGammaStep, seed: options.Seed);
        for (var i = 0; i < n; i++) if (graph.Neighbors(i).Count == 0) labels[i] = -1;
        return Similarity.SingletonsToNoise(Similarity.EnforceCoherence(points, labels, options.Level == 0 ? 0.35 : 0.5));
    }
}
