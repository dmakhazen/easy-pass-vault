using System.ComponentModel;
using System.Globalization;
using System.Windows;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>One row of the "Authenticator (OTP)" section. The codes are calculated only when their period changes.</summary>
internal sealed class OtpRow(OtpCode code, Func<string, string> translate, CultureInfo culture) : INotifyPropertyChanged
{
    /// <summary>The last seconds of a period: the current code is red, the next one is marked.</summary>
    public const int LateSeconds = 5;

    public event PropertyChangedEventHandler? PropertyChanged;
    public OtpCode Code => code;
    public string Title => code.Title;
    /// <summary>Added by the last import.</summary>
    public bool IsImported { get; init; }
    public string Login => code.Login;
    public string LoginSuffix => code.Login.Length == 0 ? "" : $" ({code.Login})";
    public bool IsReadable => code.Key is not null;
    public override string ToString() => Title + LoginSuffix;
    public string? Hint => IsReadable ? null : translate("Ключ этого кода не удалось прочитать");
    public string CopyCurrentName => translate("Скопировать текущий код") + ": " + code.Title;
    public string CopyNextName => translate("Скопировать следующий код") + ": " + code.Title;
    public string MenuName => translate("Действия с кодом") + ": " + code.Title;
    /// <summary>The timer in the table header counts 30 seconds. A code with another period shows its own.</summary>
    public Visibility OwnTimerVisibility => IsReadable && code.Period != OtpCode.DefaultPeriod ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The number of the period whose code is shown as the current one.</summary>
    public long Step { get; private set; } = -1;
    public string CurrentText { get; private set; } = "—";
    public string NextText { get; private set; } = "—";
    public double LeftPart { get; private set; } = 1;
    public string LeftText { get; private set; } = "";
    public bool IsLate { get; private set; }
    public bool CurrentCopied { get; private set; }
    public bool NextCopied { get; private set; }

    /// <summary>Seconds until the beginning of a period; negative when it has already begun.</summary>
    public double SecondsUntil(long step, DateTimeOffset now) => step * (double)code.Period - now.ToUnixTimeMilliseconds() / 1000.0;

    public void Update(DateTimeOffset now)
    {
        if (!IsReadable) return;
        long step = code.StepAt(now);
        if (step != Step)
        {
            Step = step;
            CurrentText = OtpCode.Group(code.Generate(step));
            NextText = OtpCode.Group(code.Generate(step + 1));
            Changed(nameof(CurrentText), nameof(NextText));
        }
        double left = SecondsUntil(step + 1, now);
        LeftPart = left / code.Period;
        LeftText = SecondsText(left, translate, culture);
        IsLate = left <= LateSeconds;
        Changed(nameof(LeftPart), nameof(LeftText), nameof(IsLate));
    }

    public void MarkCopied(bool current, bool next)
    {
        if (CurrentCopied == current && NextCopied == next) return;
        CurrentCopied = current;
        NextCopied = next;
        Changed(nameof(CurrentCopied), nameof(NextCopied));
    }

    public static string SecondsText(double left, Func<string, string> translate, CultureInfo culture) =>
        translate("{0} с").Replace("{0}", Math.Ceiling(left).ToString(culture));

    private void Changed(params string[] names)
    {
        foreach (string name in names) PropertyChanged?.Invoke(this, new(name));
    }
}
