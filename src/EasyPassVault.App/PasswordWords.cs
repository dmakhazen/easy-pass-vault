using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>Numbers and times of the hints about the master password in the language of the interface.</summary>
internal sealed class PasswordWords(Func<string, string> translate, CultureInfo culture)
{
    // In a text from right to left "10^24" would be turned round; after this mark it is read as letters are.
    private const string Straight = "\u200E";

    public string T(string text) => translate(text);
    public string Characters(int count) => Count(count, "{0} символ", "{0} символа@@2", "{0} символа", "{0} символов");
    public string RandomCharacters(int count) => Count(count, "{0} случайный символ", "{0} случайных символа@@2", "{0} случайных символа", "{0} случайных символов");
    /// <summary>The name of a set of characters; a few signs stand for all of them.</summary>
    public string Set(string name) => T(name) + (name.EndsWith('#') ? "…" : "");
    public string Whole(double number) => number.ToString("N0", culture);

    /// <summary>
    /// Russian has three forms and Arabic four; the others have one or two. The form for two is a row of its own in the catalogue,
    /// because in Russian it is the same as for three.
    /// </summary>
    private string Count(int n, string one, string two, string few, string many)
    {
        int tens = n % 100, ones = n % 10;
        string form = culture.TwoLetterISOLanguageName switch
        {
            "ru" => ones == 1 && tens != 11 ? one : ones is >= 2 and <= 4 && tens is < 12 or > 14 ? few : many,
            "ar" => n == 2 ? two : tens is >= 3 and <= 10 ? few : tens >= 11 ? many : one,
            "fr" or "pt" => n < 2 ? one : many,
            _ => n == 1 ? one : many
        };
        return T(form).Replace("{0}", Whole(n));
    }

    /// <summary>"5 минут", "1,2 млрд лет".</summary>
    public string Time(double seconds)
    {
        var time = MasterPassword.TimeOf(seconds);
        string text = Told(time, within: false);
        return time.LongerThanUniverse ? T("{0} — дольше возраста Вселенной").Replace("{0}", text) : text;
    }

    /// <summary>"Можно подобрать за 21 секунду".</summary>
    public string Within(double seconds) => MasterPassword.TimeOf(seconds) is { Unit: not GuessUnit.LessThanSecond } time ? T("Можно подобрать за {0}").Replace("{0}", Told(time, within: true)) : T("Можно подобрать меньше чем за секунду");

    /// <param name="within">After "за": in Russian one second and one minute have another ending, in Arabic every two.</param>
    private string Told(GuessTime time, bool within)
    {
        int n = time.Count < 1000 ? (int)time.Count : 0;
        string two = within ? "@@за 2" : "@@2";
        return time.Unit switch
        {
            GuessUnit.LessThanSecond => T("меньше секунды"),
            GuessUnit.Seconds => Count(n, within ? "{0} секунду" : "{0} секунда", "{0} секунды" + two, "{0} секунды", "{0} секунд"),
            GuessUnit.Minutes => Count(n, within ? "{0} минуту" : "{0} минута", "{0} минуты" + two, "{0} минуты", "{0} минут"),
            GuessUnit.Hours => Count(n, "{0} час", "{0} часа" + two, "{0} часа", "{0} часов"),
            GuessUnit.Days => Count(n, "{0} день", "{0} дня" + two, "{0} дня", "{0} дней"),
            _ => n > 0 ? Count(n, "{0} год", "{0} года" + two, "{0} года", "{0} лет") : ManyYears(time.Count)
        };
    }

    /// <summary>
    /// The row of the catalogue holds the great numbers of its language: where one begins and how it is said, "1e6 {0} million years".
    /// Chinese counts by ten thousands, Hindi and Bengali by lakhs and crores. Before a stroke is the form for one.
    /// </summary>
    private string ManyYears(double years)
    {
        if (years >= 1e18) return T("{0} лет").Replace("{0}", Power(Math.Log10(years)));
        string text = T("{0} лет"); double value = years;
        foreach (string scale in T("1e3 {0} тыс. лет;1e6 {0} млн лет;1e9 {0} млрд лет;1e12 {0} трлн лет;1e15 {0} квадрлн лет").Split(';'))
        {
            var parts = scale.Split(' ', 2);
            double from = double.Parse(parts[0], CultureInfo.InvariantCulture);
            if (years < from * 0.9995) break; // What is shown as a whole one is one: not "1,000 thousand".
            (value, text) = (years / from, parts[1]);
        }
        double shown = value >= 100 ? Math.Round(value) : Math.Round(value, 1);
        if (text.Split('/') is [var one, var many]) text = shown == 1 || shown < 2 && culture.TwoLetterISOLanguageName is ("fr" or "pt") ? one : many;
        return text.Replace("{0}", shown >= 100 ? Whole(shown) : shown.ToString("0.#", culture));
    }

    public static string Power(double log10) => $"{Straight}10^{Math.Floor(log10).ToString(CultureInfo.InvariantCulture)}{Straight}";
    public static string Variants(int pool, int length) => $"{Straight}{pool}^{length}{Straight}";

    /// <summary>What stands between asterisks is bold.</summary>
    public static IEnumerable<Inline> Bold(string text) => text.Split('*').Select((part, n) => new Run(part) { FontWeight = n % 2 == 1 ? FontWeights.SemiBold : FontWeights.Normal });
}
