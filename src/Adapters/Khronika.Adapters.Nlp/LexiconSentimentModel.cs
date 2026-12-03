using Khronika.Application.Ports;
using Khronika.Domain.Text;

namespace Khronika.Adapters.Nlp;

/// <summary>
/// Словникова тональність (baseline, працює без моделей). Основи слів після стемінгу TextNormalizer.
/// Оцінка = (pos − neg) / (pos + neg + 1), обрізана до [-1; 1].
/// </summary>
public sealed class LexiconSentimentModel : ISentimentModel
{
    private static readonly string[] Negative =
    [
        "удар", "обстрі", "загину", "загибе", "поране", "вибух", "атак", "руйну", "зруйно", "пожеж", "аварі", "знеструм", "відклю",
        "криз", "падінн", "дефіци", "хворо", "епідем", "грип", "затрим", "коруп", "підозр", "арешт", "смерт", "жертв", "загроз",
        "тривог", "евакуа", "втрат", "скороче", "штраф", "подорож", "знеціне", "борг", "збитк", "зниже", "негод", "ожеледи", "ураже",
        "пошкод", "шахрай", "кібера", "збій", "дтп", "постраж", "поразк", "програ", "травм", "заморо",
    ];

    private static readonly string[] Positive =
    [
        "перемо", "віднов", "запуск", "запуст", "відкри", "рекорд", "допомо", "обмін", "поверн", "звільн", "транш", "інвест",
        "успіш", "нагоро", "медал", "чвертьф", "виграл", "підтри", "укріпл", "стабіл", "зміцн", "зроста", "покращ", "безкош",
        "модерн", "ремонт", "фінал", "домовл", "угоду", "угода", "грант", "премі", "здобул", "лідер",
    ];

    public string Id => "lexicon-uk-v1";

    public float Predict(string text)
    {
        int pos = 0, neg = 0;
        foreach (var term in TextNormalizer.Terms(text))
        {
            if (Negative.Any(n => term.StartsWith(n, StringComparison.Ordinal))) neg++;
            else if (Positive.Any(p => term.StartsWith(p, StringComparison.Ordinal))) pos++;
        }
        return Math.Clamp((pos - neg) / (float)(pos + neg + 1), -1f, 1f);
    }
}
