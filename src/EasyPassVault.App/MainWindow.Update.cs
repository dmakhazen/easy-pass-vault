using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "Update the program" (window-update-full.html): the line "Version" of the menu opens it. At the start the program asks GitHub once
// whether there is a newer version and then only shows a red dot; nothing is downloaded without a click. What is downloaded,
// checked and replaced is in EasyPassVault.Core/Update. "About" uses the same small window: see MainWindow.About.cs.
public partial class MainWindow
{
    private enum UpdateView { Closed, Checking, Last, Offer, Loading, Installing, News, Problem, About, Format, NewerFormat }

    private static readonly Brush AlarmBrush = Paint.Alarm, AlarmInk = Paint.AlarmInk;

    // Fields, so the tests can use their own server, their own key, a folder of theirs and another version.
    private Func<UpdateClient> newUpdateClient = () => new(UpdateSource.GitHub, UpdateKey.BuiltIn);
    private Func<string, UpdateInstaller> newUpdateInstaller = program => new(program);
    private string programPath = Environment.ProcessPath ?? "";
    private Version appVersion = UpdateVersion.Of(typeof(MainWindow).Assembly.GetName().Version!);
    private Action closeForUpdate = null!;
    private IReadOnlyList<VersionNotes> ownNotes = ReleaseNotes.BuiltIn;

    private UpdateView updateView;
    private UpdateOffer? updateOffer; // Known since the start of the program or since the last check.
    private UpdateProblem updateProblem;
    private long updateGot, updateNeeded, updateFree;
    private Version? updatedFrom;
    private CancellationTokenSource? updateCancel;
    private TextBlock? updateGotText;
    private ProgressBar? updateBar;
    private IInputElement? updateFocusBefore;

    private bool UpdateOpen => updateView != UpdateView.Closed;
    private string AppVersionText => UpdateVersion.Display(appVersion);

    private void InitUpdate()
    {
        closeForUpdate = () => { allowClose = true; Close(); };
        UpdateLayer.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !UpdateOpen) return;
            e.Handled = true;
            if (updateView == UpdateView.About && aboutText is not null) ShowAbout(null); else LeaveUpdate();
        };
        // The line about the update belongs to the first screen after it.
        Workspace.IsVisibleChanged += (_, _) => { if (Workspace.IsVisible) { updatedFrom = null; ShowUpdated(); } };
        Loaded += (_, _) => StartUpdates(App.Arguments);
    }

    /// <summary>Once, when the window has appeared: what became of an update, and the question whether there is a newer version.</summary>
    private void StartUpdates(string[] arguments)
    {
        string program = programPath;
        if (program.Length > 0) _ = Task.Run(() => UpdateInstaller.CleanUp(program));
        if (arguments is [UpdateInstaller.UpdatedArgument, var former] && UpdateVersion.Parse(former) is { } from && from < appVersion)
        {
            updatedFrom = from;
            ShowUpdated();
        }
        if (arguments is [UpdateInstaller.FailedArgument, var name] && Enum.TryParse(name, out UpdateProblem problem) && Enum.IsDefined(problem)) ShowUpdateProblem(problem);
        if (layout.CheckUpdates) _ = CheckForUpdate(asked: false);
    }

    /// <summary>The texts that are not in the window: called with every change of the language.</summary>
    private void ApplyUpdateTexts()
    {
        AboutMenuItem.Header = T("О программе");
        ShowUpdateMark();
        ShowUpdated();
        if (UpdateOpen) ShowUpdate(updateView);
    }

    /// <summary>The red dot on the menu button and in the line of the menu.</summary>
    private void ShowUpdateMark()
    {
        bool fresh = updateOffer is not null;
        UpdateDot.Visibility = fresh ? Visibility.Visible : Visibility.Collapsed;
        string menu = T(fresh ? "Меню, есть новая версия" : "Меню");
        AutomationProperties.SetName(MenuButton, menu);
        WelcomeIntro.ShowMenu(menu, fresh);
        string version = T("Версия {0}").Replace("{0}", AppVersionText), found = fresh ? T("есть {0}").Replace("{0}", UpdateVersion.Display(updateOffer!.Version)) : "";
        AutomationProperties.SetName(AppVersionItem, version + (fresh ? ", " + found : ""));
        if (!fresh) { AppVersionItem.Header = version; return; }
        var line = new DockPanel { MinWidth = 190 };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        right.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = AlarmBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) });
        right.Children.Add(new TextBlock { Text = found, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = AlarmInk, VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(right);
        line.Children.Add(new TextBlock { Text = version, VerticalAlignment = VerticalAlignment.Center });
        AppVersionItem.Header = line;
    }

    /// <summary>"The program has been updated", above the card of the start screen.</summary>
    private void ShowUpdated()
    {
        UpdatedLine.Visibility = updatedFrom is null ? Visibility.Collapsed : Visibility.Visible;
        if (updatedFrom is null) { UpdatedLine.Child = null; return; }
        var line = new DockPanel();
        if (NewsAfterUpdate.Count > 0)
        {
            var news = new Button { Style = (Style)FindResource("TextButton"), Foreground = NowInk, Content = new TextBlock { Text = T("Что нового"), TextDecorations = TextDecorations.Underline }, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(news, T("Что нового"));
            news.Click += (_, _) => { if (!busy) ShowUpdate(UpdateView.News); };
            DockPanel.SetDock(news, Dock.Right);
            line.Children.Add(news);
        }
        var text = new TextBlock { Text = T("Программа обновлена до версии {0}").Replace("{0}", AppVersionText), FontWeight = FontWeights.SemiBold, Foreground = NowInk, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        line.Children.Add(text);
        UpdatedLine.Child = line;
    }

    private IReadOnlyList<VersionNotes> NewsAfterUpdate => updatedFrom is null ? [] : ReleaseNotes.Between(ownNotes, updatedFrom, appVersion);

    // ----- Checking -----

    private void AppVersionClick(object sender, RoutedEventArgs e)
    {
        if (busy || UpdateOpen) return;
        if (updateOffer is not null) ShowUpdate(UpdateView.Offer); else _ = CheckForUpdate(asked: true);
    }

    /// <param name="asked">The user has asked and sees the answer. Otherwise only a found version is shown, and no failure is.</param>
    private async Task CheckForUpdate(bool asked)
    {
        updateCancel?.Cancel();
        var cancel = updateCancel = new CancellationTokenSource();
        if (asked) ShowUpdate(UpdateView.Checking);
        UpdateOffer? found = null;
        UpdateProblem? problem = null;
        Version installed = appVersion;
        try
        {
            using var client = newUpdateClient();
            found = await Task.Run(() => client.Check(installed, cancel.Token));
        }
        catch (OperationCanceledException) { return; }
        catch (UpdateException ex) { problem = ex.Problem; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException) { problem = UpdateProblem.NoConnection; }
        if (cancel != updateCancel || cancel.IsCancellationRequested) return; // Closed or asked again meanwhile.
        updateCancel = null;
        if (problem is null) { updateOffer = found; ShowUpdateMark(); }
        if (!asked) return;
        if (problem is { } reason) ShowUpdateProblem(reason);
        else ShowUpdate(found is null ? UpdateView.Last : UpdateView.Offer);
    }

    /// <summary>Whether this program can install the version by itself.</summary>
    private static bool CanInstall(UpdateOffer offer) => offer.Manifest is not null;

    // ----- Installing -----

    private async Task InstallUpdate()
    {
        if (busy || updateOffer is not { Manifest: { } manifest }) return;
        // What was typed or read and not added is asked about before the download: the program will be started again.
        var vault = session;
        bool givenUp = TakeForms().Any;
        if (givenUp && !confirmDropping(T("Обновление программы"), T("Введённое, но не добавленное пропадёт."), T("Обновить"), T("Вернуться"))) { LeaveUpdate(); return; }
        if (busy) return;
        if (NeedsSaveDecision)
        {
            // The steps of the save and its failures are shown as always.
            CloseUpdate();
            if (!await SaveChanges() || busy) return;
        }
        updateCancel?.Cancel();
        var cancel = updateCancel = new CancellationTokenSource();
        updateGot = 0;
        ShowUpdate(UpdateView.Loading);
        using var client = newUpdateClient();
        var installer = newUpdateInstaller(programPath);
        try
        {
            await Task.Run(() => installer.Prepare(manifest));
            cancel.Token.ThrowIfCancellationRequested();
            await Task.Run(() => installer.Fetch(client, manifest,
                got => { if (Interlocked.Exchange(ref updateGot, got) / Megabyte != got / Megabyte) Dispatcher.BeginInvoke(ShowUpdateProgress); },
                () => Dispatcher.Invoke(() => { cancel.Token.ThrowIfCancellationRequested(); busy = true; updateGot = manifest.Size; ShowUpdate(UpdateView.Installing); }), cancel.Token));
            busy = false;
            await FinishCopy();
            if (NeedsSaveDecision && !await SaveChanges()) { CloseUpdate(); return; }
            // During the download the vault may have been hidden, because the program was not used: its edits are not saved by anybody.
            bool asked = givenUp && ReferenceEquals(hiddenVault?.Session ?? session, vault) && hiddenVault is null or { Edits.Count: 0 };
            if (!asked && !(hiddenVault is not null ? MayDropHidden()
                : !TakeForms().Any || confirmDropping(T("Обновление программы"), T("Введённое, но не добавленное пропадёт."), T("Обновить"), T("Вернуться")))) { CloseUpdate(); FocusWelcomePassword(); return; }
            busy = true;
            await Task.Run(installer.Launch);
            busy = false;
            closeForUpdate();
        }
        catch (OperationCanceledException) { }
        catch (UpdateException ex)
        {
            busy = false;
            (updateNeeded, updateFree) = (ex.Needed, ex.Free);
            ShowUpdateProblem(ex.Problem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException) { busy = false; ShowUpdateProblem(UpdateProblem.Failed); }
        finally
        {
            busy = false;
            await Task.Run(installer.Dispose);
            if (updateCancel == cancel) updateCancel = null;
        }
    }

    private const long Megabyte = 1024 * 1024;
    private string WholeMegabytes(long bytes) => Math.Max(bytes > 0 ? 1 : 0, (long)Math.Round(bytes / (double)Megabyte)).ToString(UiCulture);

    private void ShowUpdateProgress()
    {
        if (updateView != UpdateView.Loading || updateBar is null || updateGotText is null || updateOffer?.Manifest is not { } manifest) return;
        long got = Interlocked.Read(ref updateGot);
        updateBar.Value = got;
        updateGotText.Text = T("{0} из {1} МБ").Replace("{0}", WholeMegabytes(got)).Replace("{1}", WholeMegabytes(manifest.Size));
    }

    // ----- The window -----

    /// <summary>The cross, "Cancel", "Not now" and Esc. While the program is being replaced there is nothing to cancel.</summary>
    private void LeaveUpdate()
    {
        if (updateView == UpdateView.Installing) return;
        updateCancel?.Cancel();
        updateCancel = null;
        if (updateView == UpdateView.Format) RefuseFormat();
        CloseUpdate();
        (updateFocusBefore ?? MenuButton).Focus();
        updateFocusBefore = null;
        FocusWelcomePassword(); // The vault may have been closed meanwhile.
        Introduce(); // It waited for the question about the format.
    }

    /// <summary>The vault is being closed. A download has nothing of it and goes on; every other view goes away.</summary>
    private void LeaveUpdateOverVault()
    {
        if (!UpdateOpen || updateView is UpdateView.Loading or UpdateView.Installing) return;
        updateCancel?.Cancel();
        updateCancel = null;
        CloseUpdate();
        updateFocusBefore = null;
    }

    private void CloseUpdate()
    {
        updateView = UpdateView.Closed;
        aboutText = null;
        updateBar = null; updateGotText = null;
        UpdateLayer.Visibility = Visibility.Collapsed;
        UpdateLayer.Children.Clear();
    }

    private void ShowUpdateProblem(UpdateProblem problem) { updateProblem = problem; ShowUpdate(UpdateView.Problem); }

    private void ShowUpdate(UpdateView view)
    {
        if (view == UpdateView.About) { ShowAbout(aboutText); return; }
        string version = updateOffer is null ? "" : UpdateVersion.Display(updateOffer.Version);
        var close = () => Answer("Закрыть", "Primary", LeaveUpdate);
        switch (view)
        {
            case UpdateView.Checking:
                Box(view, [Headline("Проверяем обновления"), Quiet(T("Сейчас установлена версия {0}").Replace("{0}", AppVersionText))], [Answer("Отмена", "Plain", LeaveUpdate)]);
                break;
            case UpdateView.Last:
                Box(view, [Headline(T("Версия {0}").Replace("{0}", AppVersionText)), Quiet(T("Установлена последняя версия")), FormatTable()],
                    session is { CanUpgrade: true } ? [Answer("Закрыть", "Plain", LeaveUpdate), Answer("Обновить формат", "Primary", FromVersionToFormat)] : [close()], title: "Версия");
                break;
            case UpdateView.Offer when updateOffer is { } offer && CanInstall(offer):
                string edits = NeedsSaveDecision ? T("Несохранённые правки ({0}) сначала сохранятся.").Replace("{0}", PendingCount.ToString(UiCulture)) : T("Хранилище не изменится.");
                Box(view, [Headline(T("Есть версия {0}").Replace("{0}", version)),
                    Quiet(T("Сейчас установлена {0}. Программа скачает новую версию и перезапустится.").Replace("{0}", AppVersionText) + " " + edits),
                    News(ReleaseNotes.Between(offer.Manifest!.Notes, appVersion, offer.Version)), VersionExtra()],
                    [Answer("Не сейчас", "Plain", LeaveUpdate), Answer(T(NeedsSaveDecision ? "Сохранить и обновить" : "Обновить") + " · " + T("{0} МБ").Replace("{0}", WholeMegabytes(offer.Manifest.Size)), "Primary", () => _ = InstallUpdate())]);
                break;
            case UpdateView.Offer:
                Box(view, [Headline(T("Есть версия {0}").Replace("{0}", version)),
                    Quiet(T("Сейчас установлена {0}. Эта программа не может проверить подпись новой версии, поэтому сама её не установит. Скачать можно на странице выпуска.").Replace("{0}", AppVersionText)), VersionExtra()],
                    [Answer("Не сейчас", "Plain", LeaveUpdate), PageAnswer("Primary")]);
                break;
            case UpdateView.Loading:
            {
                updateBar = new ProgressBar { Minimum = 0, Maximum = updateOffer!.Manifest!.Size, Style = (Style)FindResource("UpdateBar") };
                AutomationProperties.SetName(updateBar, T("Скачиваем версию {0}").Replace("{0}", version));
                updateGotText = Quiet("");
                updateGotText.Margin = new Thickness(0, 7, 0, 0);
                Box(view, [Headline(T("Скачиваем версию {0}").Replace("{0}", version)), updateBar, updateGotText], [Answer("Отмена", "Plain", LeaveUpdate)]);
                ShowUpdateProgress();
                break;
            }
            case UpdateView.Installing:
            {
                var cancel = Answer("Отмена", "Plain", () => { });
                cancel.IsEnabled = false;
                var text = Quiet(T("Программа сейчас перезапустится"));
                text.Margin = new Thickness(0, 7, 0, 0);
                Box(view, [Headline("Проверяем и устанавливаем"), new ProgressBar { Maximum = 1, Value = 1, Style = (Style)FindResource("UpdateBar") }, text], [cancel], closable: false);
                break;
            }
            case UpdateView.News:
                Box(view, [Headline("Что нового"), News(NewsAfterUpdate)], [close()]);
                break;
            case UpdateView.Problem:
                ShowProblem(version);
                break;
            case UpdateView.Format when session is { CanUpgrade: true } vault:
                ShowFormatOffer(vault);
                break;
            case UpdateView.NewerFormat when session is { IsNewerFormat: true } vault:
                ShowNewerFormat(vault);
                break;
        }
    }

    /// <summary>What went wrong and what to do. In every case the program and the vault are as they were.</summary>
    private void ShowProblem(string version)
    {
        const string same = "Программа и хранилище не изменились.";
        var (title, text, retry, page) = updateProblem switch
        {
            UpdateProblem.NoConnection => ("Нет связи с интернетом", "Проверить обновления не удалось. Программа и хранилище не изменились.", true, false),
            UpdateProblem.BadAnswer => ("Обновления сейчас недоступны", "GitHub ответил не так, как ожидалось. Попробуйте позже. Программа и хранилище не изменились.", true, false),
            UpdateProblem.Interrupted => ("Загрузка прервалась", "Связь с интернетом пропала. " + same, true, false),
            UpdateProblem.NotSigned => ("У новой версии нет подписи автора", "Её мог выложить кто-то другой, поэтому программа её не установит. Не скачивайте её сами.", false, false),
            UpdateProblem.BadSignature => ("Подпись новой версии не подошла", "Файл могли подменить, поэтому программа его не установит. Не скачивайте его сами.", false, false),
            UpdateProblem.WrongFile or UpdateProblem.BadArchive => ("Скачанный файл не прошёл проверку", "Это не тот файл, который подписал автор. Он удалён. " + same, true, false),
            UpdateProblem.NotNewer => ("Программа уже обновлена", "Закройте программу и откройте её снова.", false, false),
            UpdateProblem.NoAccess => ("Нет прав на запись в папку программы", "Перенесите папку с программой, например, в «Документы» или скачайте новую версию на странице выпуска.", false, true),
            UpdateProblem.NoSpace => ("На диске с программой не хватает места", updateNeeded > 0 ? "Нужно {0} МБ, свободно {1} МБ. Освободите место и повторите." : "Освободите место и повторите.", true, false),
            UpdateProblem.OtherWindow => ("Программа открыта ещё в одном окне", "Закройте его и повторите. " + same, true, false),
            UpdateProblem.WontStart => ("Новая версия не запустилась", "Осталась прежняя версия {2}. Хранилище не изменилось.", false, true),
            UpdateProblem.NoKey or UpdateProblem.NotPublished => ("Эта программа не обновляется сама", "Скачать новую версию можно на странице выпуска.", false, true),
            _ => ("Обновление не установилось", "Осталась прежняя версия {2}. Хранилище не изменилось.", true, false)
        };
        // Two sentences that go together are translated one by one.
        string words = text.EndsWith(". " + same, StringComparison.Ordinal) && updateProblem is UpdateProblem.Interrupted or UpdateProblem.WrongFile or UpdateProblem.BadArchive or UpdateProblem.OtherWindow
            ? T(text[..^(same.Length + 1)]) + " " + T(same) : T(text);
        words = words.Replace("{0}", WholeMegabytes(updateNeeded)).Replace("{1}", WholeMegabytes(updateFree)).Replace("{2}", AppVersionText);
        List<Button> buttons = [Answer("Закрыть", retry || page ? "Plain" : "Primary", LeaveUpdate)];
        if (page) buttons.Add(PageAnswer("Primary"));
        if (retry) buttons.Add(Answer("Повторить", "Primary", () =>
        {
            // After a failed download the same version is taken again, otherwise the question to GitHub is repeated.
            if (updateOffer is { Manifest: not null } && updateProblem is not (UpdateProblem.NoConnection or UpdateProblem.BadAnswer)) _ = InstallUpdate(); else _ = CheckForUpdate(asked: true);
        }));
        Box(UpdateView.Problem, updateProblem is UpdateProblem.NoConnection or UpdateProblem.BadAnswer ? [Headline(title), Quiet(words), VersionExtra()] : [Headline(title), Quiet(words)], buttons);
    }

    /// <summary>The formats of the vault are also in the other answers to a click on the version: without the internet there is no last version to tell about.</summary>
    private StackPanel VersionExtra()
    {
        var table = FormatTable();
        if (session is not { CanUpgrade: true }) return table;
        var update = Answer("Обновить формат", "Plain", FromVersionToFormat);
        update.HorizontalAlignment = HorizontalAlignment.Right;
        update.Margin = new Thickness(0, 10, 0, 0);
        table.Children.Add(update);
        return table;
    }

    private void FromVersionToFormat() { CloseUpdate(); AskForFormat(); }

    private Button PageAnswer(string style) => Answer("Открыть страницу выпуска", style, () =>
    {
        Uri page = updateOffer?.Page ?? UpdateSource.GitHub.Latest;
        LeaveUpdate();
        OpenAddress(page);
    });

    private void OpenAddress(Uri address)
    {
        try { openInBrowser(address); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { ShowError(T("Не удалось открыть браузер.")); }
    }

    // ----- The parts of the window -----

    private TextBlock Headline(string text) => new() { Text = T(text), FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private static TextBlock Quiet(string text) => new() { Text = text, FontSize = 13.5, LineHeight = 18, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };

    private Button Answer(string text, string style, Action click)
    {
        var button = DialogButton(text, style, click);
        if (style == "Plain") button.Style = (Style)FindResource(typeof(Button)); // Light green, as in the mockup.
        button.MinHeight = 36;
        button.Padding = new Thickness(13, 5, 13, 5);
        return button;
    }

    /// <summary>The version on the left, its changes on the right.</summary>
    private UIElement News(IReadOnlyList<VersionNotes> notes)
    {
        if (notes.Count == 0) return new StackPanel();
        var table = new Grid();
        table.ColumnDefinitions.Add(new() { Width = new GridLength(62) }); table.ColumnDefinitions.Add(new());
        foreach (var note in notes)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var name = new TextBlock { Text = UpdateVersion.Display(UpdateVersion.Parse(note.Version)!), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = NowInk, Margin = new Thickness(0, row == 0 ? 0 : 6, 0, 0) };
            var texts = new StackPanel { Margin = name.Margin };
            foreach (var change in note.Changes)
                texts.Children.Add(new TextBlock { Text = ReleaseNotes.TextFor(change, UiCulture.Name), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, texts.Children.Count == 0 ? 0 : 4, 0, 0) });
            Grid.SetRow(name, row); Grid.SetRow(texts, row); Grid.SetColumn(texts, 1);
            table.Children.Add(name); table.Children.Add(texts);
        }
        return new Border { Child = table, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 16, 0, 0) };
    }

    private void Box(UpdateView view, IEnumerable<UIElement> body, IReadOnlyList<Button> buttons, bool closable = true, string title = "Обновление программы", double width = 520, UIElement? fixedBody = null)
    {
        if (!UpdateOpen) updateFocusBefore = Keyboard.FocusedElement;
        updateView = view;
        if (view != UpdateView.Loading) { updateBar = null; updateGotText = null; }

        var close = new Button { Content = "×", Style = (Style)FindResource("Mini"), Width = 32, Height = 32, Padding = new Thickness(0), FontSize = 17, IsEnabled = closable, ToolTip = T("Закрыть") };
        AutomationProperties.SetName(close, T("Закрыть"));
        close.Click += (_, _) => LeaveUpdate();
        DockPanel.SetDock(close, Dock.Right);
        var head = new DockPanel();
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = T(title), FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        var top = new Border { Child = head, Background = Paint.PanelLow, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(12, 12, 0, 0), Padding = new Thickness(22, 12, 12, 12) };
        DockPanel.SetDock(top, Dock.Top);

        // Filled from the right, so in a narrow window the main button stays below on the right.
        var answers = new WrapPanel { FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(18, 12, 18, 20) };
        for (int n = buttons.Count - 1; n >= 0; n--) { buttons[n].TabIndex = n; answers.Children.Add(buttons[n]); }
        DockPanel.SetDock(answers, Dock.Bottom);

        var parts = new StackPanel { Margin = new Thickness(22, 18, 22, 0) };
        foreach (var part in body) parts.Children.Add(part);
        var page = new DockPanel();
        page.Children.Add(top);
        page.Children.Add(answers);
        page.Children.Add(fixedBody ?? new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = parts });
        var box = new Border
        {
            Child = page, Background = Paint.Popup, CornerRadius = new CornerRadius(12), MaxWidth = width, Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center,
            Effect = Marks.Shadow(40, 16, 0.35)
        };
        AutomationProperties.SetName(box, T(title));
        UpdateLayer.Children.Clear();
        UpdateLayer.Children.Add(box);
        UpdateLayer.Visibility = Visibility.Visible;
        (buttons.FirstOrDefault(button => button.IsEnabled) ?? close).Focus();
    }
}
