using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// Expiry dates: "Valid until" of an entry and dates of single lines of a text (expiry-mockup.html, "inside the line").
// The date of a line is the mark "[до 10.01.2027]" in the text itself; TextMarkupView draws a label over it. A date only
// marks: nothing is changed or deleted when it passes. No date is ever chosen by the program: the default is "No date".
public partial class MainWindow
{
    private static readonly Brush[] ToneBacks = [Paint.GoodBack, Paint.WarnBack, Paint.BadBack];
    private static readonly Brush[] ToneInks = [Paint.GoodInk, Paint.WarnInk, Paint.BadInk];

    // A field, so the tests can move the day.
    private Func<DateOnly> todayNow = () => DateOnly.FromDateTime(DateTime.Now);
    private DateOnly shownDay;
    private DispatcherTimer? dayTimer;

    // The date window: for the open entry (no lines) or for lines of its text, given by their starts.
    private IReadOnlyList<int> expiryLines = [];
    private DateOnly? expiryChoice;
    private DateOnly expiryMonth;
    private IInputElement? expiryFocusBefore;
    private bool ExpiryOpen => ExpiryOverlay.Visibility == Visibility.Visible;
    private bool TextHasDates => draft is not null && ExpiryMarks.IsAllowed(draft);

    private void InitExpiry()
    {
        ((ItemTitleConverter)Resources["ItemTitleConverter"]).DescribeExpiry = DescribeItem;
        TextCompositionManager.AddPreviewTextInputStartHandler(TextField, (_, _) => KeepMarkLast());
        TextField.PreviewTextInput += (_, _) => KeepMarkLast();
        DataObject.AddPastingHandler(TextField, (_, _) => KeepMarkLast());
        TextField.PreviewMouseDown += (_, _) => markupView?.EndPointing();
        foreach (var item in new[] { TextMenuCut, TextMenuCopy, TextMenuPaste, TextMenuAll }) item.CommandTarget = TextField;
    }

    // ----- Words -----

    /// <summary>"6 дней", "1 day": Russian and Arabic have several forms, the other languages one or two.</summary>
    private string DaysText(int days)
    {
        string culture = Languages[language].Culture;
        int hundred = days % 100, ten = days % 10;
        if (culture == "ar" && days == 2) return "يومان";
        string form = culture switch
        {
            "ru" => hundred is >= 11 and <= 14 ? "{0} дней" : ten == 1 ? "{0} день" : ten is >= 2 and <= 4 ? "{0} дня" : "{0} дней",
            "ar" => days == 1 ? "{0} день" : hundred is >= 3 and <= 10 ? "{0} дня" : "{0} дней",
            _ => days == 1 ? "{0} день" : "{0} дней"
        };
        return T(form).Replace("{0}", days.ToString(UiCulture));
    }

    private string LongText(int left) => left switch
    {
        < 0 => T("закончился {0} назад").Replace("{0}", DaysText(-left)),
        0 => T("заканчивается сегодня"),
        _ => T("осталось {0}").Replace("{0}", DaysText(left))
    };

    private string UntilText(DateOnly date) => T("до {0}").Replace("{0}", Expiry.Format(date));

    /// <summary>The words of a mark: the date while it is far, the days that are left or have passed near it.</summary>
    private (string Text, string Short, ExpiryTone Tone) DescribeDate(DateOnly date)
    {
        int left = Expiry.DaysLeft(date, todayNow());
        var tone = Expiry.ToneOf(left);
        string brief = tone switch
        {
            ExpiryTone.Over => T("{0} назад").Replace("{0}", DaysText(-left)),
            ExpiryTone.Soon => left == 0 ? T("сегодня") : DaysText(left),
            _ => UntilText(date)
        };
        return (tone == ExpiryTone.Soon ? LongText(left) : brief, brief, tone);
    }

    /// <summary>For a row of the list: only what needs attention. Null when there is nothing.</summary>
    private (string Text, string Hint, ExpiryTone Tone)? DescribeItem(VaultItem item)
    {
        if (Expiry.Nearest(item) is not { } date) return null;
        var (_, brief, tone) = DescribeDate(date);
        return tone == ExpiryTone.Calm ? null : (brief, T("Действует до") + " " + Expiry.Format(date), tone);
    }

    // ----- Marks next to the title -----

    private void UpdateTitleMarks()
    {
        TitleMarks.Children.Clear();
        if (draft is null) return;
        if (draft.Expires is { } date)
        {
            var (text, brief, tone) = DescribeDate(date);
            string full = tone == ExpiryTone.Over ? LongText(Expiry.DaysLeft(date, todayNow())) : text;
            TitleMarks.Children.Add(new Border
            {
                Background = ToneBacks[(int)tone], CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = T("Действует до") + " " + Expiry.Format(date),
                Child = new TextBlock { Text = compact ? brief : full, FontSize = 12, Foreground = ToneInks[(int)tone] }
            });
        }
    }

    /// <summary>Everything that shows dates of the open item. Called after any change of the draft, the language or the day.</summary>
    private void ShowExpiry()
    {
        shownDay = todayNow();
        UpdateTitleMarks();
        ExpiryButton.Visibility = TextHasDates ? Visibility.Visible : Visibility.Collapsed;
        markupView?.SetDates(TextHasDates ? DescribeDate : null);
        MarkQuick(ExpiryQuick, draft?.Expires);
    }

    private void StartDayTimer()
    {
        shownDay = todayNow();
        if (dayTimer is null)
        {
            dayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            dayTimer.Tick += (_, _) => CheckDay();
        }
        dayTimer.Start();
    }

    /// <summary>A program left open over midnight shows the new day.</summary>
    private void CheckDay()
    {
        if (busy || session is null || shownDay == todayNow()) return;
        RefreshLists();
        ShowExpiry();
    }

    // ----- "Valid until" of an entry -----

    private static DateOnly QuickDate(DateOnly today, string tag) => tag == "y" ? today.AddYears(1) : today.AddDays(int.Parse(tag, CultureInfo.InvariantCulture));

    /// <summary>The quick button that gives the shown date is marked; "No date" when there is none.</summary>
    private void MarkQuick(Panel buttons, DateOnly? date)
    {
        var today = todayNow();
        foreach (Button button in buttons.Children)
        {
            string tag = (string)button.Tag;
            bool chosen = tag.Length == 0 ? date is null : date == QuickDate(today, tag);
            button.Background = chosen ? ToneBacks[0] : Paint.ControlPlain;
            button.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
            if (chosen) button.BorderBrush = (Brush)FindResource("Green"); else button.ClearValue(BorderBrushProperty);
            AutomationProperties.SetItemStatus(button, chosen ? "✓" : "");
        }
    }

    private void SetEntryExpiry(DateOnly? date, bool typed = false)
    {
        if (busy || draft is not { Kind: ItemKind.Login } || draft.Expires == date) { if (!typed) ShowEntryDate(); return; }
        draft = draft with { Expires = date };
        TrackDraft();
        if (!typed) ShowEntryDate();
        UpdateSaveState();
        RefreshLists();
        ReportDate(date);
    }

    private void ShowEntryDate()
    {
        bool before = updating;
        updating = true;
        ExpiryField.Text = draft?.Expires is { } date ? Expiry.Format(date) : "";
        ExpiryError.Visibility = Visibility.Collapsed;
        updating = before;
        MarkQuick(ExpiryQuick, draft?.Expires);
    }

    private void ReportDate(DateOnly? date) => Status.Text = date is { } day
        ? T("Действует до {0}. Нажмите «Сохранить», чтобы записать в файл").Replace("{0}", Expiry.Format(day))
        : T("Срок убран. Нажмите «Сохранить», чтобы записать в файл");

    private void ExpiryFieldChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || busy || draft is null) return;
        string text = ExpiryField.Text.Trim();
        bool valid = Expiry.TryParse(text, out var date);
        // While the date is being typed the entry keeps its previous one.
        ExpiryError.Visibility = !valid && text.Length >= 10 ? Visibility.Visible : Visibility.Collapsed;
        if (valid) SetEntryExpiry(date, typed: true); else if (text.Length == 0) SetEntryExpiry(null, typed: true);
    }

    private void ExpiryFieldLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (draft is null || updating) return;
        string text = ExpiryField.Text.Trim();
        bool wrong = text.Length > 0 && !Expiry.TryParse(text, out _);
        ShowEntryDate();
        if (wrong) Status.Text = T("Такой даты нет. Пример: 31.01.2027");
    }

    private void ExpiryQuickClick(object sender, RoutedEventArgs e)
    {
        string tag = (string)((Button)sender).Tag;
        SetEntryExpiry(tag.Length == 0 ? null : QuickDate(todayNow(), tag));
    }

    private void ExpiryCalendarClick(object sender, RoutedEventArgs e)
    {
        if (!busy && draft is { Kind: ItemKind.Login }) OpenExpiry([], draft.Expires, new Rect(ExpiryField.TranslatePoint(new Point(), Root), ExpiryField.RenderSize));
    }

    // ----- Dates of lines -----

    /// <summary>"Term" button and the item of the text menu: for the selected lines, or for the line with the caret.</summary>
    private void LineExpiryClick(object sender, RoutedEventArgs e)
    {
        if (busy || !TextHasDates || jsonView) return;
        OpenLineExpiry(ExpiryMarks.Lines(TextField.Text, TextField.SelectionStart, TextField.SelectionLength));
    }

    private void OpenLineExpiry(IReadOnlyList<int> lines)
    {
        if (lines.Count == 0) { Status.Text = T("Сначала поставьте курсор на строку с текстом"); return; }
        DateOnly? date = lines.Select(line => ExpiryMarks.At(TextField.Text, line)?.Date).FirstOrDefault(found => found is not null);
        markupView?.StartPointing(lines);
        Rect first = TextField.GetRectFromCharacterIndex(lines[0]), last = TextField.GetRectFromCharacterIndex(TextMarkup.LineEnd(TextField.Text, lines[^1]));
        Point corner = TextField.TranslatePoint(new Point(first.X + 40, first.Top), Root);
        OpenExpiry(lines, date, new Rect(corner, new Size(1, Math.Max(0, last.Bottom - first.Top))));
    }

    private void RemoveLineExpiryClick(object sender, RoutedEventArgs e)
    {
        if (!busy && TextHasDates) SetLineDates(ExpiryMarks.Lines(TextField.Text, TextField.SelectionStart, TextField.SelectionLength), null);
    }

    private void SetLineDates(IReadOnlyList<int> lines, DateOnly? date)
    {
        if (ExpiryMarks.Set(TextField.Text, lines, date) is not { } edit) return;
        ApplyTextEdit(edit);
        markupView?.StartPointing([]); // The labels stay on the line with the caret until the user goes on editing.
        ReportDate(date);
    }

    private void TextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Without a selection the menu is about the line under the mouse, so the caret goes there.
        if (e.CursorLeft >= 0 && TextField.SelectionLength == 0 && TextField.GetCharacterIndexFromPoint(Mouse.GetPosition(TextField), true) is >= 0 and var index)
            TextField.CaretIndex = index;
        UpdateTextMenu();
    }

    private void UpdateTextMenu()
    {
        var lines = TextHasDates ? ExpiryMarks.Lines(TextField.Text, TextField.SelectionStart, TextField.SelectionLength) : [];
        bool dated = lines.Any(line => ExpiryMarks.At(TextField.Text, line) is not null);
        TextMenuLine.Visibility = TextMenuDate.Visibility = TextHasDates ? Visibility.Visible : Visibility.Collapsed;
        TextMenuDate.Header = T(dated ? "Изменить срок действия" : "Добавить срок действия");
        TextMenuDate.IsEnabled = lines.Count > 0;
        TextMenuNoDate.Visibility = dated ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyExpiryTexts()
    {
        TextMenuCut.Header = T("Вырезать"); TextMenuCopy.Header = T("Копировать"); TextMenuPaste.Header = T("Вставить"); TextMenuAll.Header = T("Выделить всё");
        TextMenuNoDate.Header = T("Убрать срок");
        ShowExpiry();
    }

    /// <summary>A click on a label opens the date window for its line; the caret stays where it was.</summary>
    private void TextFieldPressed(object sender, MouseButtonEventArgs e)
    {
        if (busy || e.ClickCount > 1 || markupView?.LabelAt(e.GetPosition(TextField)) is not { } label) return;
        e.Handled = true;
        OpenLineExpiry([label.Mark.LineStart]);
    }

    private void TextFieldMouseMove(object sender, MouseEventArgs e)
    {
        var label = markupView?.LabelAt(e.GetPosition(TextField));
        if (label is null) { TextField.ClearValue(CursorProperty); TextField.ClearValue(ToolTipProperty); return; }
        TextField.Cursor = Cursors.Hand;
        TextField.ToolTip = T("Действует до {0}. Нажмите, чтобы изменить").Replace("{0}", Expiry.Format(label.Value.Mark.Date));
    }

    /// <summary>Text typed or pasted right after a mark goes before it: a mark works only at the end of its line.</summary>
    private void KeepMarkLast()
    {
        if (!TextHasDates || TextField.SelectionLength > 0) return;
        int position = ExpiryMarks.TypingPosition(TextField.Text, TextField.CaretIndex);
        if (position != TextField.CaretIndex) TextField.CaretIndex = position;
    }

    private void TextFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.System)) markupView?.EndPointing();
        if (!busy && Keyboard.Modifiers == ModifierKeys.None && EditNearMark(e.Key)) e.Handled = true;
    }

    /// <summary>Enter, Backspace and Delete next to a mark. True when the key has done its work here.</summary>
    private bool EditNearMark(Key key)
    {
        if (!TextHasDates || TextField.SelectionLength > 0 || key is not (Key.Enter or Key.Back or Key.Delete)) return false;
        if (key == Key.Enter) { TextField.CaretIndex = ExpiryMarks.EnterPosition(TextField.Text, TextField.CaretIndex); return false; }
        if (ExpiryMarks.Erase(TextField.Text, TextField.CaretIndex, backspace: key == Key.Back) is not { } edit) return false;
        ApplyTextEdit(edit);
        return true;
    }

    // ----- The date window -----

    private void OpenExpiry(IReadOnlyList<int> lines, DateOnly? date, Rect anchor)
    {
        expiryFocusBefore = Keyboard.FocusedElement;
        expiryLines = lines;
        expiryChoice = date;
        ExpiryCaption.Text = lines.Count == 0 ? T("Срок действия записи") : lines.Count == 1 ? T("Срок действия строки") : T("Срок действия строк: {0}").Replace("{0}", lines.Count.ToString(UiCulture));
        string text = TextField.Text;
        ExpiryQuote.Visibility = lines.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (lines.Count == 1) ExpiryQuote.Text = text[lines[0]..(ExpiryMarks.At(text, lines[0])?.BodyEnd ?? TextMarkup.LineEnd(text, lines[0]))];
        var shown = date ?? todayNow();
        expiryMonth = new DateOnly(shown.Year, shown.Month, 1);
        ExpiryOverlay.Visibility = Visibility.Visible;
        ShowExpiryChoice(updateField: true);
        // Under the line, above it when there is no room below, and always inside the window.
        ExpiryOverlay.UpdateLayout();
        double width = ExpiryBox.ActualWidth, height = ExpiryBox.ActualHeight;
        double top = anchor.Bottom + 6 + height <= Root.ActualHeight - 6 ? anchor.Bottom + 6 : anchor.Top - 6 - height >= 6 ? anchor.Top - 6 - height : Math.Max(6, Root.ActualHeight - 6 - height);
        Canvas.SetLeft(ExpiryBox, Math.Max(6, Math.Min(anchor.X, Root.ActualWidth - 10 - width)));
        Canvas.SetTop(ExpiryBox, top);
        ForgetUndo(ExpiryInput); // The date of another line may have been here.
        ExpiryInput.Focus();
        ExpiryInput.SelectAll();
    }

    private void CloseExpiry()
    {
        if (!ExpiryOpen) return;
        ExpiryOverlay.Visibility = Visibility.Collapsed;
        ExpiryQuote.Text = ExpiryInput.Text = "";
        ForgetUndo(ExpiryInput);
        expiryLines = [];
        expiryChoice = null;
        markupView?.EndPointing();
        expiryFocusBefore?.Focus();
        expiryFocusBefore = null;
    }

    private void ShowExpiryChoice(bool updateField)
    {
        if (updateField)
        {
            bool before = updating; updating = true;
            ExpiryInput.Text = expiryChoice is { } chosen ? Expiry.Format(chosen) : "";
            updating = before;
        }
        MarkQuick(ExpiryWindowQuick, expiryChoice);
        bool wrong = ExpiryInput.Text.Trim().Length > 0 && !Expiry.TryParse(ExpiryInput.Text, out _);
        ExpiryDone.IsEnabled = !wrong;
        var (text, tone) = wrong ? (T("Такой даты нет. Пример: 31.01.2027"), ExpiryTone.Over) : expiryChoice is { } date
            ? (LongText(Expiry.DaysLeft(date, todayNow())), Expiry.ToneOf(Expiry.DaysLeft(date, todayNow()))) : (T("Без срока"), ExpiryTone.Calm);
        ExpiryResult.Background = wrong ? Brushes.Transparent : ToneBacks[(int)tone];
        ExpiryResultText.Text = text;
        ExpiryResultText.Foreground = ToneInks[(int)tone];
        ShowMonth();
    }

    /// <summary>Six weeks, so the window does not change its height. The first day of the week follows the language.</summary>
    private void ShowMonth()
    {
        var culture = UiCulture;
        ExpiryMonthName.Text = expiryMonth.ToDateTime(TimeOnly.MinValue).ToString("MMMM", culture) + " " + expiryMonth.Year.ToString(CultureInfo.InvariantCulture);
        int firstDay = (int)culture.DateTimeFormat.FirstDayOfWeek;
        if (ExpiryDays.Children.Count == 0)
        {
            for (int i = 0; i < 7; i++) ExpiryDays.Children.Add(new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("Secondary"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            for (int i = 0; i < 42; i++)
            {
                var button = new Button { Style = (Style)FindResource("CalendarDay") };
                button.Click += (sender, _) => { expiryChoice = (DateOnly)((Button)sender).Tag; ShowExpiryChoice(updateField: true); };
                ExpiryDays.Children.Add(button);
            }
        }
        for (int i = 0; i < 7; i++) ((TextBlock)ExpiryDays.Children[i]).Text = culture.DateTimeFormat.AbbreviatedDayNames[(firstDay + i) % 7];
        var today = todayNow();
        int start = expiryMonth.DayNumber - ((int)expiryMonth.DayOfWeek - firstDay + 7) % 7;
        for (int i = 0; i < 42; i++)
        {
            var button = (Button)ExpiryDays.Children[7 + i];
            // The calendar of .NET ends with the year 9999, which other programs write for "never": there is no day to show after it.
            bool exists = start + i >= DateOnly.MinValue.DayNumber && start + i <= DateOnly.MaxValue.DayNumber;
            button.Visibility = exists ? Visibility.Visible : Visibility.Hidden;
            if (!exists) continue;
            var day = DateOnly.FromDayNumber(start + i);
            bool chosen = day == expiryChoice;
            button.Tag = day;
            button.Content = day.Day.ToString(CultureInfo.InvariantCulture);
            button.Background = chosen ? (Brush)FindResource("Green") : Brushes.Transparent;
            button.Foreground = chosen ? Paint.OnAccent : day.Month == expiryMonth.Month ? (Brush)FindResource("DayInk") : (Brush)FindResource("DayQuiet");
            button.BorderBrush = day == today ? (Brush)FindResource("Green") : Brushes.Transparent;
            AutomationProperties.SetName(button, Expiry.Format(day));
        }
    }

    private void ExpiryMonthBack(object sender, RoutedEventArgs e) => MoveMonth(-1);
    private void ExpiryMonthForward(object sender, RoutedEventArgs e) => MoveMonth(1);

    private void MoveMonth(int step)
    {
        if (expiryMonth.Year * 12 + expiryMonth.Month + step is var month && (month > 9999 * 12 + 12 || month < 13)) return;
        var moved = expiryMonth.AddMonths(step);
        if (moved.Year is < 2000 or > 2999) return;
        expiryMonth = moved;
        ShowMonth();
    }

    private void ExpiryWindowQuickClick(object sender, RoutedEventArgs e)
    {
        string tag = (string)((Button)sender).Tag;
        expiryChoice = tag.Length == 0 ? null : QuickDate(todayNow(), tag);
        if (expiryChoice is { } date) expiryMonth = new DateOnly(date.Year, date.Month, 1);
        ShowExpiryChoice(updateField: true);
    }

    private void ExpiryInputChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || !ExpiryOpen) return;
        expiryChoice = Expiry.TryParse(ExpiryInput.Text, out var date) ? date : null;
        if (expiryChoice is not null) expiryMonth = new DateOnly(date.Year, date.Month, 1);
        ShowExpiryChoice(updateField: false);
    }

    private void ExpiryDoneClick(object sender, RoutedEventArgs e)
    {
        if (busy || !ExpiryDone.IsEnabled) return;
        var (lines, date) = (expiryLines, expiryChoice);
        CloseExpiry();
        if (lines.Count == 0) SetEntryExpiry(date); else SetLineDates(lines, date);
    }

    private void ExpiryCancelClick(object sender, RoutedEventArgs e) => CloseExpiry();

    private void ExpiryBackdropDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ExpiryOverlay)) { e.Handled = true; CloseExpiry(); }
    }

    private void ExpiryWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; CloseExpiry(); }
        else if (e.Key == Key.Enter && e.OriginalSource is TextBox) { e.Handled = true; ExpiryDoneClick(sender, e); }
    }
}
