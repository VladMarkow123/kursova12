namespace Khronika.Adapters.Clustering;

/// <summary>Неорієнтований зважений граф для Leiden.</summary>
public sealed class WeightedGraph
{
    private readonly Dictionary<int, double>[] _adj;

    public WeightedGraph(int nodeCount)
    {
        _adj = Enumerable.Range(0, nodeCount).Select(_ => new Dictionary<int, double>()).ToArray();
    }

    public int NodeCount => _adj.Length;
    public IReadOnlyDictionary<int, double> Neighbors(int v) => _adj[v];

    public void AddEdge(int a, int b, double w)
    {
        if (a == b || w <= 0) return;
        _adj[a][b] = _adj[a].GetValueOrDefault(b) + w;
        _adj[b][a] = _adj[b].GetValueOrDefault(a) + w;
    }

    public double Degree(int v) => _adj[v].Values.Sum();
    public double TotalWeight => Enumerable.Range(0, NodeCount).Sum(Degree) / 2;
}

/// <summary>
/// Алгоритм Leiden (Traag, Waltman &amp; van Eck, 2019) для модулярності з параметром роздільності γ.
/// Фази: швидке переміщення вузлів → уточнення (refinement) → агрегація за уточненим розбиттям.
/// Уточнення детерміноване (жадібне, θ → 0) — заради відтворюваності експериментів.
/// </summary>
public static class Leiden
{
    private sealed class Level
    {
        public required Dictionary<int, double>[] Adj { get; init; }   // без петель
        public required double[] SelfLoop { get; init; }               // вага внутрішніх ребер агрегованого вузла
        public required double[] Degree { get; init; }                 // ступінь у вихідному графі
        public int N => Adj.Length;
    }

    public static int[] Run(WeightedGraph graph, double resolution = 1.0, int seed = 42, int maxIterations = 10)
    {
        var n = graph.NodeCount;
        if (n == 0) return [];
        var level = new Level
        {
            Adj = Enumerable.Range(0, n).Select(v => graph.Neighbors(v).ToDictionary(kv => kv.Key, kv => kv.Value)).ToArray(),
            SelfLoop = new double[n],
            Degree = Enumerable.Range(0, n).Select(graph.Degree).ToArray(),
        };
        var m2 = level.Degree.Sum();                 // 2m
        if (m2 == 0) return Enumerable.Range(0, n).ToArray();

        var rng = new Random(seed);
        var nodeToAggregate = Enumerable.Range(0, n).ToArray();   // вихідний вузол → вузол поточного рівня
        var partition = Enumerable.Range(0, n).ToArray();         // вузол поточного рівня → спільнота

        for (var iter = 0; iter < maxIterations; iter++)
        {
            MoveNodesFast(level, partition, resolution, m2, rng);
            var communities = partition.Distinct().Count();
            if (communities == level.N) break;      // кожна спільнота — один вузол: збіжність

            var refined = Refine(level, partition, resolution, m2, rng);
            var (next, map) = Aggregate(level, refined);

            // Початкове розбиття агрегованого графа — за НЕуточненим розбиттям (суть Leiden).
            var nextPartition = new int[next.N];
            for (var v = 0; v < level.N; v++) nextPartition[map[v]] = partition[v];

            for (var i = 0; i < n; i++) nodeToAggregate[i] = map[nodeToAggregate[i]];
            level = next;
            partition = Renumber(nextPartition);
        }

        var result = new int[n];
        for (var i = 0; i < n; i++) result[i] = partition[nodeToAggregate[i]];
        return Renumber(result);
    }

    /// <summary>Модулярність Q = Σ_c [ e_c/m − γ (K_c / 2m)² ].</summary>
    public static double Modularity(WeightedGraph graph, int[] membership, double resolution = 1.0)
    {
        var m = graph.TotalWeight;
        if (m == 0) return 0;
        var internalW = new Dictionary<int, double>();
        var degreeSum = new Dictionary<int, double>();
        for (var v = 0; v < graph.NodeCount; v++)
        {
            var c = membership[v];
            degreeSum[c] = degreeSum.GetValueOrDefault(c) + graph.Degree(v);
            foreach (var (u, w) in graph.Neighbors(v))
                if (u > v && membership[u] == c) internalW[c] = internalW.GetValueOrDefault(c) + w;
        }
        return degreeSum.Keys.Sum(c => internalW.GetValueOrDefault(c) / m - resolution * Math.Pow(degreeSum[c] / (2 * m), 2));
    }

    // ── Фаза 1: швидке локальне переміщення з чергою ─────────────────────────
    private static void MoveNodesFast(Level g, int[] partition, double gamma, double m2, Random rng)
    {
        var commDegree = new Dictionary<int, double>();
        for (var v = 0; v < g.N; v++) commDegree[partition[v]] = commDegree.GetValueOrDefault(partition[v]) + g.Degree[v];

        var order = Enumerable.Range(0, g.N).OrderBy(_ => rng.Next()).ToList();
        var queue = new Queue<int>(order);
        var inQueue = new bool[g.N];
        foreach (var v in order) inQueue[v] = true;
        var nextFree = g.N; // нові порожні спільноти

        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            inQueue[v] = false;
            var current = partition[v];
            var kv = g.Degree[v];

            var weightsTo = new Dictionary<int, double>();
            foreach (var (u, w) in g.Adj[v]) weightsTo[partition[u]] = weightsTo.GetValueOrDefault(partition[u]) + w;

            commDegree[current] -= kv;
            var best = current;
            var bestGain = weightsTo.GetValueOrDefault(current) - gamma * kv * commDegree[current] / m2;
            var aloneGain = 0.0;
            foreach (var (c, w) in weightsTo.OrderBy(x => x.Key))
            {
                var gain = w - gamma * kv * commDegree[c] / m2;
                if (gain > bestGain + 1e-12) { best = c; bestGain = gain; }
            }
            if (aloneGain > bestGain + 1e-12) { best = nextFree++; bestGain = aloneGain; commDegree[best] = 0; }

            commDegree[best] = commDegree.GetValueOrDefault(best) + kv;
            if (best == current) continue;
            partition[v] = best;
            foreach (var u in g.Adj[v].Keys)
                if (!inQueue[u] && partition[u] != best) { queue.Enqueue(u); inQueue[u] = true; }
        }
    }

    // ── Фаза 2: уточнення всередині кожної спільноти ─────────────────────────
    private static int[] Refine(Level g, int[] partition, double gamma, double m2, Random rng)
    {
        var refined = Enumerable.Range(0, g.N).ToArray();
        var refDegree = g.Degree.ToArray();          // ступінь уточненої спільноти (індекс = id)
        var singleton = Enumerable.Repeat(true, g.N).ToArray();

        foreach (var community in Enumerable.Range(0, g.N).GroupBy(v => partition[v]))
        {
            var members = community.ToList();
            if (members.Count == 1) continue;
            var memberSet = members.ToHashSet();
            var commK = members.Sum(v => g.Degree[v]);

            foreach (var v in members.OrderBy(_ => rng.Next()))
            {
                if (!singleton[v]) continue;
                var kv = g.Degree[v];
                var toComm = g.Adj[v].Where(e => memberSet.Contains(e.Key)).Sum(e => e.Value);
                if (toComm < gamma * kv * (commK - kv) / m2) continue;   // вузол погано зв'язаний зі спільнотою

                var weightsTo = new Dictionary<int, double>();
                foreach (var (u, w) in g.Adj[v])
                    if (memberSet.Contains(u)) weightsTo[refined[u]] = weightsTo.GetValueOrDefault(refined[u]) + w;

                var best = refined[v];
                var bestGain = 0.0;
                foreach (var (s, w) in weightsTo.OrderBy(x => x.Key))
                {
                    if (s == refined[v]) continue;
                    if (!WellConnected(g, refined, s, memberSet, commK, refDegree[s], gamma, m2)) continue;
                    var gain = w - gamma * kv * refDegree[s] / m2;
                    if (gain > bestGain + 1e-12) { best = s; bestGain = gain; }
                }
                if (best == refined[v]) continue;

                refDegree[refined[v]] -= kv;
                refined[v] = best;
                refDegree[best] += kv;
                singleton[v] = false;
                foreach (var u in members.Where(u => refined[u] == best)) singleton[u] = false;
            }
        }
        return refined;
    }

    private static bool WellConnected(Level g, int[] refined, int s, HashSet<int> community, double commK, double sK, double gamma, double m2)
    {
        double cut = 0;
        foreach (var v in community.Where(v => refined[v] == s))
            foreach (var (u, w) in g.Adj[v])
                if (community.Contains(u) && refined[u] != s) cut += w;
        return cut >= gamma * sK * (commK - sK) / m2;
    }

    // ── Фаза 3: агрегація ────────────────────────────────────────────────────
    private static (Level Next, int[] Map) Aggregate(Level g, int[] refined)
    {
        var map = Renumber(refined);
        var count = map.Max() + 1;
        var adj = Enumerable.Range(0, count).Select(_ => new Dictionary<int, double>()).ToArray();
        var self = new double[count];
        var degree = new double[count];
        for (var v = 0; v < g.N; v++)
        {
            var a = map[v];
            degree[a] += g.Degree[v];
            self[a] += g.SelfLoop[v];
            foreach (var (u, w) in g.Adj[v])
            {
                var b = map[u];
                if (a == b) self[a] += w / 2;   // кожне внутрішнє ребро зустрічається двічі
                else adj[a][b] = adj[a].GetValueOrDefault(b) + w;
            }
        }
        return (new Level { Adj = adj, SelfLoop = self, Degree = degree }, map);
    }

    private static int[] Renumber(int[] labels)
    {
        var ids = new Dictionary<int, int>();
        return labels.Select(l => ids.TryGetValue(l, out var id) ? id : ids[l] = ids.Count).ToArray();
    }
}
