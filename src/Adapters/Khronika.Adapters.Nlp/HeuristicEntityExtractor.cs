using System.Text.RegularExpressions;
using Khronika.Application.Ports;
using Khronika.Domain;
using Khronika.Domain.Text;

namespace Khronika.Adapters.Nlp;

/// <summary>
/// Базовий екстрактор сутностей без моделі: словник (місця, організації) + капіталізація
/// (дві великі літери поспіль → людина; абревіатура → організація). Нормалізація — стемінг кожного слова,
/// тож «Харкові» і «Харкова» збігаються.
/// </summary>
public sealed partial class HeuristicEntityExtractor : IEntityExtractor
{
    private static readonly (string Stem, string Name, EntityType Type)[] Gazetteer =
    [
        .. new[] { "Київ", "Харків", "Одес", "Дніпр", "Львів", "Запоріж", "Херсон", "Миколаїв", "Суми", "Сумщин", "Полтав", "Чернігів",
                   "Вінниц", "Житомир", "Ужгород", "Карпат", "Донеч", "Донбас", "Крим", "Салтівк", "Вовчанськ", "Покровськ",
                   "Стамбул", "Брюссел", "Варшав", "Вашингтон", "Женев", "Буковел", "Україн", "Польщ", "Туреччин", "Європ", "Закарпатт" }
            .Select(s => (Stem(s), s, EntityType.Location)),
        .. new[] { "НБУ", "МЗС", "МВФ", "ЗСУ", "ДСНС", "МОЗ", "МОН", "НКРЕКП", "НАТО", "ЄС", "ООН", "СБУ", "НАБУ", "ТЦК", "УЄФА", "ФІФА",
                   "Укренерго", "Нафтогаз", "Укрзалізниц", "Кабмін", "Мінфін", "Мінекономік", "Міноборон", "Мінцифр", "Дія", "Резерв",
                   "Шахтар", "Динамо", "Ворскл", "Верховн", "Рада", "Генштаб", "Нацполіц", "ДТЕК", "Енергоатом", "Ощадбанк", "ПриватБанк",
                   "Укрпошт", "Monobank", "Starlink", "WTA", "УКЦ" }
            .Select(s => (Stem(s), s, EntityType.Organization)),
        // чергування голосних в українських відмінках: Київ → Києва/Києві, Харків → Харкова, Львів → Львова
        ("києв", "Київ", EntityType.Location), ("харков", "Харків", EntityType.Location), ("львов", "Львів", EntityType.Location),
        ("дніпра", "Дніпро", EntityType.Location), ("одеси", "Одеса", EntityType.Location), ("сумах", "Суми", EntityType.Location),
    ];

    public IReadOnlyList<EntityMention> Extract(string text)
    {
        var result = new List<EntityMention>();
        var seen = new HashSet<string>();
        foreach (var sentence in SentenceSplit().Split(text))
        {
            var tokens = WordRegex().Matches(sentence).Select(m => m.Value).ToList();
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (!char.IsUpper(token[0])) continue;

                var gaz = Lookup(token);
                if (gaz is not null)
                {
                    Add(result, seen, new EntityMention(token, gaz.Value.Name, gaz.Value.Type));
                    continue;
                }

                if (token.Length >= 2 && token.All(c => char.IsUpper(c) || char.IsDigit(c)))
                {
                    Add(result, seen, new EntityMention(token, token, EntityType.Organization));
                    continue;
                }

                // Дві капіталізовані поспіль (не на початку речення) → ім'я та прізвище.
                if (i > 0 && i + 1 < tokens.Count && char.IsUpper(tokens[i + 1][0]) && Lookup(tokens[i + 1]) is null
                    && !TextNormalizer.IsStopWord(token))
                {
                    var name = $"{token} {tokens[i + 1]}";
                    Add(result, seen, new EntityMention(name, $"{Stem(token)} {Stem(tokens[i + 1])}", EntityType.Person));
                    i++;
                    continue;
                }

                if (i > 0 && token.Length > 3 && !TextNormalizer.IsStopWord(token))
                    Add(result, seen, new EntityMention(token, Stem(token), EntityType.Misc));
            }
        }
        return result;
    }

    private static (string Stem, string Name, EntityType Type)? Lookup(string token)
    {
        var stem = Stem(token);
        foreach (var g in Gazetteer)
            if (stem.StartsWith(g.Stem, StringComparison.Ordinal) || (g.Stem.Length > 3 && g.Stem.StartsWith(stem, StringComparison.Ordinal) && stem.Length >= 4))
                return g;
        return null;
    }

    private static void Add(List<EntityMention> list, HashSet<string> seen, EntityMention m)
    {
        if (seen.Add(m.Normalized + "|" + m.Type)) list.Add(m);
    }

    private static string Stem(string word) => TextNormalizer.Stem(TextNormalizer.Normalize(word).Trim());

    [GeneratedRegex(@"(?<=[.!?…])\s+")]
    private static partial Regex SentenceSplit();

    [GeneratedRegex(@"[\p{L}\p{N}'’ʼ-]+")]
    private static partial Regex WordRegex();
}
