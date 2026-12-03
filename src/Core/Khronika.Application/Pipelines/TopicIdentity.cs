namespace Khronika.Application.Pipelines;

/// <summary>
/// Інваріант 6: подія і тема зберігають Id між перерахунками.
/// Зіставлення — за множинами статей (а не Id подій: ті змінюються, коли перша стаття виходить за вікно),
/// мірою перекриття |A∩B| / min(|A|,|B|) ≥ 0.5. На відміну від Jaccard вона не карає зростання
/// (тема 10 → 25 подій має Jaccard 0.4, але перекриття 1.0) і вихід старих статей за вікно.
/// Жадібно: спершу пари з найбільшою кількістю спільних статей — при злитті двох тем Id дістається
/// більшій, при розпаді — більшій частині.
/// </summary>
public static class TopicIdentity
{
    public const double MinOverlap = 0.5;

    public static void StabilizeEvents(IReadOnlyList<NewsEvent> current, IReadOnlyList<NewsEvent> previous)
    {
        var ids = Match(
            current.Select(e => (e.Id, Keys(e.Articles))).ToList(),
            previous.Select(e => (e.Id, Keys(e.Articles))).ToList());
        for (var i = 0; i < current.Count; i++) current[i].Id = ids[i];
    }

    public static void Stabilize(IReadOnlyList<Topic> current, IReadOnlyList<Topic> previous)
    {
        Apply(current, previous);
        foreach (var topic in current)
        {
            var oldParent = previous.FirstOrDefault(p => p.Id == topic.Id);
            Apply(topic.Children, oldParent?.Children ?? []);
            foreach (var child in topic.Children) child.ParentId = topic.Id;
        }
    }

    private static void Apply(IReadOnlyList<Topic> current, IReadOnlyList<Topic> previous)
    {
        var ids = Match(
            current.Select(t => (t.Id, Keys(t.Articles))).ToList(),
            previous.Select(t => (t.Id, Keys(t.Articles))).ToList());
        for (var i = 0; i < current.Count; i++) current[i].Id = ids[i];
    }

    private static HashSet<string> Keys(IEnumerable<Domain.Article> articles) =>
        articles.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>Нові Id для поточних елементів (за порядком); незіставлені зберігають свій Id, але без колізій.</summary>
    private static string[] Match(List<(string Id, HashSet<string> Keys)> current, List<(string Id, HashSet<string> Keys)> previous)
    {
        var ids = current.Select(c => c.Id).ToArray();
        var matched = new bool[current.Count];
        var usedPrev = new HashSet<string>(StringComparer.Ordinal);

        if (previous.Count > 0)
        {
            // Інвертований індекс «стаття → попередній елемент»: O(статей), а не O(n·m) перетинів множин.
            var owner = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var j = 0; j < previous.Count; j++)
                foreach (var key in previous[j].Keys) owner.TryAdd(key, j);

            var pairs = new List<(int Cur, int Prev, int Shared, double Overlap)>();
            for (var i = 0; i < current.Count; i++)
            {
                var shared = new Dictionary<int, int>();
                foreach (var key in current[i].Keys)
                    if (owner.TryGetValue(key, out var j)) shared[j] = shared.GetValueOrDefault(j) + 1;
                foreach (var (j, n) in shared)
                {
                    var overlap = (double)n / Math.Min(current[i].Keys.Count, previous[j].Keys.Count);
                    if (overlap >= MinOverlap) pairs.Add((i, j, n, overlap));
                }
            }

            foreach (var (i, j, _, _) in pairs
                .OrderByDescending(p => p.Shared).ThenByDescending(p => p.Overlap)
                .ThenBy(p => previous[p.Prev].Id, StringComparer.Ordinal))
            {
                if (matched[i] || usedPrev.Contains(previous[j].Id)) continue;
                ids[i] = previous[j].Id;
                matched[i] = true;
                usedPrev.Add(previous[j].Id);
            }
        }

        // Новий елемент не повинен випадково зайняти Id, який щойно отримав зіставлений.
        for (var i = 0; i < ids.Length; i++)
            if (!matched[i] && usedPrev.Contains(ids[i])) ids[i] += "~" + current[i].Keys.Count;
        EnsureUnique(ids);
        return ids;
    }

    private static void EnsureUnique(string[] ids)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < ids.Length; i++)
        {
            var id = ids[i];
            for (var n = 1; !seen.Add(id); n++) id = $"{ids[i]}~{n}";
            ids[i] = id;
        }
    }
}
