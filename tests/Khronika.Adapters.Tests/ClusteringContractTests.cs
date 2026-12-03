using Khronika.Adapters.Clustering;
using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Adapters.Tests;

/// <summary>
/// Контрактний набір порту ITopicClusterer (docs/06 §6.2): кожен підхід C1/C2/C3 має поводитися однаково
/// на базових властивостях — інакше порівняння в «Лабораторії» нечесне.
/// </summary>
public abstract class TopicClustererContract
{
    protected abstract ITopicClusterer Create();

    /// <summary>Дві щільні групи в протилежних напрямках + невеликий шум.</summary>
    protected static List<float[]> Blobs(int perBlob, int seed = 1)
    {
        var rng = new Random(seed);
        var points = new List<float[]>();
        for (var b = 0; b < 2; b++)
            for (var i = 0; i < perBlob; i++)
            {
                var v = new float[16];
                v[b * 8] = 1;
                for (var k = 0; k < v.Length; k++) v[k] += (float)(rng.NextDouble() * 0.15);
                points.Add(VectorMath.Normalize(v));
            }
        return points;
    }

    private static double[] W(int n) => Enumerable.Repeat(1.0, n).ToArray();

    [Fact]
    public void Empty_input_returns_empty_labels() =>
        Create().Cluster([], [], new ClusteringOptions()).ShouldBeEmpty();

    [Fact]
    public void Returns_one_label_per_point()
    {
        var points = Blobs(10);
        Create().Cluster(points, W(points.Count), new ClusteringOptions()).Length.ShouldBe(points.Count);
    }

    [Fact]
    public void Is_deterministic_with_fixed_seed()
    {
        var points = Blobs(20);
        var a = Create().Cluster(points, W(points.Count), new ClusteringOptions(Seed: 7));
        var b = Create().Cluster(points, W(points.Count), new ClusteringOptions(Seed: 7));
        a.ShouldBe(b);
    }

    [Fact]
    public void Separates_two_well_separated_blobs()
    {
        var points = Blobs(18);
        var labels = Create().Cluster(points, W(points.Count), new ClusteringOptions());
        var first = labels.Take(18).Where(l => l >= 0).GroupBy(l => l).MaxBy(g => g.Count())!.Key;
        var second = labels.Skip(18).Where(l => l >= 0).GroupBy(l => l).MaxBy(g => g.Count())!.Key;
        first.ShouldNotBe(second);
        labels.Take(18).Count(l => l == second).ShouldBe(0);
    }

    [Fact]
    public void Noise_is_minus_one_and_clusters_have_at_least_two_members()
    {
        var points = Blobs(12);
        var labels = Create().Cluster(points, W(points.Count), new ClusteringOptions());
        labels.Where(l => l >= 0).GroupBy(l => l).ShouldAllBe(g => g.Count() >= 2);
        labels.ShouldAllBe(l => l >= -1);
    }

    [Fact]
    public void Handles_hundreds_of_points_quickly()
    {
        var points = Blobs(150);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Create().Cluster(points, W(points.Count), new ClusteringOptions());
        sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
    }
}

public sealed class GreedyCentroidContractTests : TopicClustererContract
{
    protected override ITopicClusterer Create() => new GreedyCentroidClusterer();
}

public sealed class UmapHdbscanContractTests : TopicClustererContract
{
    protected override ITopicClusterer Create() => new UmapHdbscanClusterer();
}

public sealed class KnnLeidenContractTests : TopicClustererContract
{
    protected override ITopicClusterer Create() => new KnnLeidenClusterer();

    private sealed class Store(Dictionary<string, double> values) : IThresholdStore
    {
        public double Get(string key, double fallback) => values.GetValueOrDefault(key, fallback);
        public void Set(string key, double value) => values[key] = value;
    }

    [Fact]
    public void Gamma_is_read_per_embedder_and_higher_gamma_gives_more_topics()
    {
        var points = Blobs(20);
        var w = Enumerable.Repeat(1.0, points.Count).ToArray();
        var store = new Store(new() { [KnnLeidenClusterer.GammaKey("fine")] = 4.0, [KnnLeidenClusterer.GammaKey("coarse")] = 0.2 });
        var clusterer = new KnnLeidenClusterer(store);
        int Topics(string embedder) =>
            clusterer.Cluster(points, w, new ClusteringOptions(EmbedderId: embedder)).Where(l => l >= 0).Distinct().Count();

        Topics("fine").ShouldBeGreaterThan(Topics("coarse"));   // γ береться з ключа свого подання
        Topics("unknown").ShouldBe(new KnnLeidenClusterer().Cluster(points, w, new ClusteringOptions()).Where(l => l >= 0).Distinct().Count());
    }
}

public class LeidenTests
{
    /// <summary>Клуб карате Закарі (1977): 34 вузли, 78 ребер — класичний еталон виявлення спільнот.</summary>
    public static WeightedGraph KarateClub()
    {
        int[,] edges =
        {
            {0,1},{0,2},{0,3},{0,4},{0,5},{0,6},{0,7},{0,8},{0,10},{0,11},{0,12},{0,13},{0,17},{0,19},{0,21},{0,31},
            {1,2},{1,3},{1,7},{1,13},{1,17},{1,19},{1,21},{1,30},{2,3},{2,7},{2,8},{2,9},{2,13},{2,27},{2,28},{2,32},
            {3,7},{3,12},{3,13},{4,6},{4,10},{5,6},{5,10},{5,16},{6,16},{8,30},{8,32},{8,33},{9,33},{13,33},{14,32},{14,33},
            {15,32},{15,33},{18,32},{18,33},{19,33},{20,32},{20,33},{22,32},{22,33},{23,25},{23,27},{23,29},{23,32},{23,33},
            {24,25},{24,27},{24,31},{25,31},{26,29},{26,33},{27,33},{28,31},{28,33},{29,32},{29,33},{30,32},{30,33},{31,32},
            {31,33},{32,33},
        };
        var g = new WeightedGraph(34);
        for (var i = 0; i < edges.GetLength(0); i++) g.AddEdge(edges[i, 0], edges[i, 1], 1);
        return g;
    }

    [Fact]
    public void Karate_club_has_78_edges() => KarateClub().TotalWeight.ShouldBe(78);

    [Fact]
    public void Finds_high_modularity_partition_on_karate_club()
    {
        var g = KarateClub();
        var membership = Leiden.Run(g, seed: 42);
        // відомий максимум ≈ 0.4198; Louvain/Leiden зазвичай дають ≥ 0.40
        Leiden.Modularity(g, membership).ShouldBeGreaterThanOrEqualTo(0.40);
        membership.Distinct().Count().ShouldBeInRange(3, 5);
    }

    [Fact]
    public void Leader_nodes_end_up_in_different_communities()
    {
        var m = Leiden.Run(KarateClub(), seed: 1);
        m[0].ShouldNotBe(m[33]);   // інструктор і президент клубу
    }

    [Fact]
    public void Disconnected_cliques_become_separate_communities()
    {
        var g = new WeightedGraph(8);
        for (var a = 0; a < 4; a++) for (var b = a + 1; b < 4; b++) { g.AddEdge(a, b, 1); g.AddEdge(a + 4, b + 4, 1); }
        var m = Leiden.Run(g);
        m.Take(4).Distinct().Count().ShouldBe(1);
        m.Skip(4).Distinct().Count().ShouldBe(1);
        m[0].ShouldNotBe(m[4]);
    }

    [Fact]
    public void Higher_resolution_gives_more_communities()
    {
        var g = KarateClub();
        Leiden.Run(g, resolution: 2.0).Distinct().Count()
            .ShouldBeGreaterThanOrEqualTo(Leiden.Run(g, resolution: 0.5).Distinct().Count());
    }
}
