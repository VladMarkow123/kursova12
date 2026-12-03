namespace Khronika.Domain.Evaluation;

public sealed record BCubedScore(double Precision, double Recall, double F1);

public sealed record PairScore(double Precision, double Recall, double F1, int TruePositives, int FalsePositives, int FalseNegatives);

/// <summary>
/// Метрики якості кластеризації. Вхід — словники «елемент → мітка кластера» для передбачення й істини.
/// Оцінюються лише елементи, присутні в обох словниках.
/// </summary>
public static class ClusteringMetrics
{
    /// <summary>B-cubed (Bagga &amp; Baldwin, 1998): середні по елементах precision/recall.</summary>
    public static BCubedScore BCubed<TItem>(IReadOnlyDictionary<TItem, string> predicted, IReadOnlyDictionary<TItem, string> gold)
        where TItem : notnull
    {
        var items = Common(predicted, gold);
        if (items.Count == 0) return new BCubedScore(0, 0, 0);

        var predGroups = items.GroupBy(i => predicted[i]).ToDictionary(g => g.Key, g => g.ToHashSet());
        var goldGroups = items.GroupBy(i => gold[i]).ToDictionary(g => g.Key, g => g.ToHashSet());

        double p = 0, r = 0;
        foreach (var item in items)
        {
            var pc = predGroups[predicted[item]];
            var gc = goldGroups[gold[item]];
            var correct = pc.Count(gc.Contains);
            p += (double)correct / pc.Count;
            r += (double)correct / gc.Count;
        }
        p /= items.Count;
        r /= items.Count;
        return new BCubedScore(p, r, p + r == 0 ? 0 : 2 * p * r / (p + r));
    }

    /// <summary>Нормалізована взаємна інформація (NMI, середнє арифметичне ентропій — як sklearn за замовчуванням).</summary>
    public static double Nmi<TItem>(IReadOnlyDictionary<TItem, string> predicted, IReadOnlyDictionary<TItem, string> gold)
        where TItem : notnull
    {
        var items = Common(predicted, gold);
        var n = (double)items.Count;
        if (n == 0) return 0;

        var pc = items.GroupBy(i => predicted[i]).ToDictionary(g => g.Key, g => (double)g.Count());
        var gc = items.GroupBy(i => gold[i]).ToDictionary(g => g.Key, g => (double)g.Count());
        var joint = items.GroupBy(i => (predicted[i], gold[i])).ToDictionary(g => g.Key, g => (double)g.Count());

        double mi = 0;
        foreach (var ((p, g), nij) in joint)
            mi += nij / n * Math.Log(n * nij / (pc[p] * gc[g]));

        var hp = -pc.Values.Sum(c => c / n * Math.Log(c / n));
        var hg = -gc.Values.Sum(c => c / n * Math.Log(c / n));
        if (hp == 0 && hg == 0) return 1.0;     // обидва — один кластер
        var denom = (hp + hg) / 2;
        return denom == 0 ? 0 : Math.Max(0, mi / denom);
    }

    /// <summary>Adjusted Rand Index (Hubert &amp; Arabie, 1985).</summary>
    public static double Ari<TItem>(IReadOnlyDictionary<TItem, string> predicted, IReadOnlyDictionary<TItem, string> gold)
        where TItem : notnull
    {
        var items = Common(predicted, gold);
        var n = items.Count;
        if (n < 2) return 1.0;

        static double C2(double x) => x * (x - 1) / 2;
        var sumJoint = items.GroupBy(i => (predicted[i], gold[i])).Sum(g => C2(g.Count()));
        var sumPred = items.GroupBy(i => predicted[i]).Sum(g => C2(g.Count()));
        var sumGold = items.GroupBy(i => gold[i]).Sum(g => C2(g.Count()));
        var expected = sumPred * sumGold / C2(n);
        var max = (sumPred + sumGold) / 2;
        return max - expected == 0 ? 1.0 : (sumJoint - expected) / (max - expected);
    }

    /// <summary>Метрики на парах «в одному кластері» (для класифікатора «одна подія?»).</summary>
    public static PairScore Pairs(IEnumerable<(bool Predicted, bool Gold)> decisions)
    {
        int tp = 0, fp = 0, fn = 0;
        foreach (var (pred, gold) in decisions)
        {
            if (pred && gold) tp++;
            else if (pred) fp++;
            else if (gold) fn++;
        }
        var precision = tp + fp == 0 ? 0 : (double)tp / (tp + fp);
        var recall = tp + fn == 0 ? 0 : (double)tp / (tp + fn);
        var f1 = precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall);
        return new PairScore(precision, recall, f1, tp, fp, fn);
    }

    /// <summary>
    /// 95% інтервал мінливості метрики через підвибірки груп істини (подій) без повернення (80%).
    /// Ресемплінг з поверненням для кластерних метрик некоректний: копії однієї події
    /// штучно змінюють precision, тому використовується subsampling (Politis &amp; Romano, 1994).
    /// </summary>
    public static (double Low, double High) SubsampleCi(
        IReadOnlyDictionary<string, string> predicted,
        IReadOnlyDictionary<string, string> gold,
        Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>, double> metric,
        int iterations = 500, double fraction = 0.8, int seed = 42)
    {
        var groups = Common(predicted, gold).GroupBy(i => gold[i]).Select(g => g.ToList()).ToList();
        if (groups.Count < 2) return (0, 0);
        var rng = new Random(seed);
        var take = Math.Max(1, (int)Math.Round(groups.Count * fraction));
        var values = new double[iterations];
        for (var it = 0; it < iterations; it++)
        {
            var chosen = groups.OrderBy(_ => rng.Next()).Take(take).SelectMany(g => g).ToList();
            values[it] = metric(
                chosen.ToDictionary(i => i, i => predicted[i]),
                chosen.ToDictionary(i => i, i => gold[i]));
        }
        Array.Sort(values);
        return (values[(int)(0.025 * iterations)], values[Math.Max(0, (int)(0.975 * iterations) - 1)]);
    }

    private static List<TItem> Common<TItem>(IReadOnlyDictionary<TItem, string> a, IReadOnlyDictionary<TItem, string> b)
        where TItem : notnull =>
        a.Keys.Where(b.ContainsKey).ToList();
}
