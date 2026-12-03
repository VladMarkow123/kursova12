using Khronika.Domain.Evaluation;

namespace Khronika.Domain.Tests;

public class ClusteringMetricsTests
{
    private static Dictionary<string, string> L(params string[] labels) =>
        labels.Select((l, i) => (i, l)).ToDictionary(x => $"a{x.i}", x => x.l);

    [Fact]
    public void Perfect_clustering_scores_one()
    {
        var gold = L("x", "x", "y", "y", "z");
        var pred = L("1", "1", "2", "2", "3");
        ClusteringMetrics.BCubed(pred, gold).F1.ShouldBe(1.0, 1e-12);
        ClusteringMetrics.Nmi(pred, gold).ShouldBe(1.0, 1e-12);
        ClusteringMetrics.Ari(pred, gold).ShouldBe(1.0, 1e-12);
    }

    [Fact]
    public void Nmi_and_ari_match_scikit_learn()
    {
        // sklearn: normalized_mutual_info_score([0,0,0,1,1,1],[0,0,1,1,2,2]) = 0.5158037429793889
        //          adjusted_rand_score(...)                                 = 0.24242424242424243
        var gold = L("0", "0", "0", "1", "1", "1");
        var pred = L("0", "0", "1", "1", "2", "2");
        ClusteringMetrics.Nmi(pred, gold).ShouldBe(0.5158037429793889, 1e-9);
        ClusteringMetrics.Ari(pred, gold).ShouldBe(0.24242424242424243, 1e-9);
    }

    [Fact]
    public void BCubed_matches_hand_computed_example()
    {
        // gold: {a0,a1,a2} {a3,a4}; pred: {a0,a1} {a2,a3,a4}
        // precision: a0 1, a1 1, a2 1/3, a3 2/3, a4 2/3 → 11/15; recall: a0 2/3, a1 2/3, a2 1/3, a3 1, a4 1 → 11/15
        var gold = L("g1", "g1", "g1", "g2", "g2");
        var pred = L("p1", "p1", "p2", "p2", "p2");
        var s = ClusteringMetrics.BCubed(pred, gold);
        s.Precision.ShouldBe(11.0 / 15, 1e-12);
        s.Recall.ShouldBe(11.0 / 15, 1e-12);
    }

    [Fact]
    public void All_in_one_cluster_has_full_recall_and_low_precision()
    {
        var gold = L("a", "b", "c", "d");
        var pred = L("x", "x", "x", "x");
        var s = ClusteringMetrics.BCubed(pred, gold);
        s.Recall.ShouldBe(1.0);
        s.Precision.ShouldBe(0.25);
    }

    [Fact]
    public void Items_missing_from_either_side_are_ignored()
    {
        var gold = new Dictionary<string, string> { ["a"] = "1", ["b"] = "1", ["only-gold"] = "2" };
        var pred = new Dictionary<string, string> { ["a"] = "x", ["b"] = "x", ["only-pred"] = "y" };
        ClusteringMetrics.BCubed(pred, gold).F1.ShouldBe(1.0);
    }

    [Fact]
    public void Pair_scores_count_confusion()
    {
        var s = ClusteringMetrics.Pairs([(true, true), (true, false), (false, true), (false, false)]);
        s.TruePositives.ShouldBe(1);
        s.FalsePositives.ShouldBe(1);
        s.FalseNegatives.ShouldBe(1);
        s.F1.ShouldBe(0.5, 1e-12);
    }

    [Fact]
    public void Subsample_interval_contains_point_estimate_and_is_reproducible()
    {
        var gold = L(Enumerable.Range(0, 60).Select(i => $"g{i / 3}").ToArray());
        var pred = L(Enumerable.Range(0, 60).Select(i => $"p{i / 4}").ToArray());
        var value = ClusteringMetrics.BCubed(pred, gold).F1;
        var ci1 = ClusteringMetrics.SubsampleCi(pred, gold, (p, g) => ClusteringMetrics.BCubed(p, g).F1);
        var ci2 = ClusteringMetrics.SubsampleCi(pred, gold, (p, g) => ClusteringMetrics.BCubed(p, g).F1);
        ci1.ShouldBe(ci2);
        ci1.Low.ShouldBeLessThanOrEqualTo(value + 0.05);
        ci1.High.ShouldBeGreaterThanOrEqualTo(value - 0.05);
    }
}
