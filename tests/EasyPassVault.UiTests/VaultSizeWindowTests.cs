using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>The window "Vault size" and its row in the settings, drawn without a screen. The names and the proportions are those of the mockup.</summary>
internal sealed class VaultSizeWindowTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static readonly string[] Parts = ["Вложения", "История", "Файлы", "Записи", "Остальное"];
    private int width = 1164;

    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("Vault size window: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private UserControl Size => (UserControl)Get("sizeView")!;
    private T Part<T>(string name) => (T)Size.FindName(name);
    private T Control<T>(string name) => (T)window.FindName(name);
    private bool IsOpen => ((Grid)Get("sizeOverlay")!).Visibility == Visibility.Visible;
    private static void Click(ButtonBase button) { if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true; button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
    private static string Shown(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;
    private static bool IsSeen(FrameworkElement element) { for (DependencyObject? at = element; at is not null; at = LogicalTreeHelper.GetParent(at)) if (at is UIElement { Visibility: not Visibility.Visible }) return false; return true; }

    private static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Inside<T>(child)) yield return nested;
        }
    }

    private string Text => string.Join("|", Inside<TextBlock>(Size).Where(IsSeen).Select(Shown).Where(text => text.Length > 0));
    private ToggleButton Row(string name) => Inside<ToggleButton>(Part<StackPanel>("Rows")).Single(row => Shown(Inside<TextBlock>((Grid)row.Content).First()) == name);
    private string[] RowTexts(string name) => Inside<TextBlock>((Grid)Row(name).Content).Select(Shown).ToArray();
    private Button Named(string text) => Inside<Button>(Size).First(button => IsSeen(button) && button.Content as string == text);

    private static void Await(Task task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var dispatcher = Dispatcher.CurrentDispatcher;
            task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        task.GetAwaiter().GetResult();
    }

    /// <param name="name">The picture; null: only the layout is needed.</param>
    private void Draw(string? name, int height = 721)
    {
        // Twice: the distances depend on the width that is known after the first pass.
        void Lay()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout();
            }
        }
        Lay();
        if (name is null) return;
        FontFit.Look(view, "size " + name, Lay);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
    }

    /// <summary>Every text fits into the card and no text of a line runs into the next one.</summary>
    private void AssertFits(string where)
    {
        var card = Part<Border>("Card");
        foreach (var element in Inside<FrameworkElement>(Size).Where(element => element is TextBlock or ButtonBase && IsSeen(element) && element.ActualWidth > 0))
        {
            var place = element.TransformToAncestor(card).TransformBounds(new Rect(element.RenderSize));
            Assert(place.Left >= 0 && place.Right <= card.ActualWidth + 0.5, $"{where}: “{(element is TextBlock block ? Shown(block) : element)}” leaves the window");
            if (element is TextBlock { TextWrapping: TextWrapping.NoWrap } line)
            {
                line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert(line.DesiredSize.Width - line.Margin.Left - line.Margin.Right <= line.ActualWidth + 0.5, $"{where}: “{Shown(line)}” is cut");
            }
        }
    }

    private void OpenSettings() { Call("SettingsClick", window, new RoutedEventArgs()); view.UpdateLayout(); }
    private Button? LookButton => Inside<Button>(Control<StackPanel>("SettingsRows")).SingleOrDefault(button => button.Tag as string == "size");
    private string SettingsText => string.Join("|", Inside<TextBlock>(Control<StackPanel>("SettingsRows")).Select(Shown));
    private void Open() { Await((Task)Call("OpenVaultSize")!); }

    private static byte[] Noise(int seed, int size) { var data = new byte[size]; new Random(seed).NextBytes(data); return data; }
    private static string Noisy(int seed, int length) { var random = new Random(seed); return string.Concat(Enumerable.Range(0, length).Select(_ => (char)random.Next('a', 'z' + 1))); }
    private static string NewId() => Convert.ToHexString(Guid.NewGuid().ToByteArray());
    private static VaultAttachment Attached(string name, int seed, int kilobytes) => new(name, AttachmentContent.FromBytes(Noise(seed, kilobytes * 1024)), DateTime.UtcNow);

    /// <summary>The vault of the mockup: 9 attachments, 37 former versions with 4 old attachments, 14 text files, 148 entries.</summary>
    private string MakeDemo(out string router)
    {
        string path = Path.Combine(root, "demo-vault.kdbx");
        using var vault = TestVault.Create(path, password);
        string home = vault.Folders[1].Id, work = vault.Folders[2].Id, notes = vault.Folders[3].Id;
        var history = new HistoryOptions { Versions = 50, AttachmentBytes = HistoryOptions.Everything };
        void Save(params VaultItem[] items) => vault.SaveChanges(new() { Items = items }, new SaveOptions { History = history });
        VaultItem Login(string title) => new(NewId(), home, ItemKind.Login, title, "demo", "Fictional-1", "https://example.test");
        VaultItem File1(string title, string folder, int kilobytes, int seed) => new(NewId(), folder, ItemKind.Text, title, Text: Noisy(seed, kilobytes * 1024));
        var modem = Login("Роутер") with { Attachments = [Attached("видео-инструкция.mp4", 1, 5324)] };
        router = modem.Id;
        var bank = Login("Банк Demo") with { Attachments = [Attached("договор.pdf", 2, 2150), Attached("старый 1.pdf", 11, 742), Attached("старый 2.pdf", 12, 742)] };
        var mail = Login("Почта Example") with { Attachments = [Attached("скан.png", 3, 1433), Attached("старый 3.pdf", 13, 742), Attached("старый 4.pdf", 14, 742)] };
        var small = Login("Мелочи") with { Attachments = [.. Enumerable.Range(0, 6).Select(n => Attached($"мелочь {n}.txt", 20 + n, 188))] };
        var noted = Enumerable.Range(0, 7).Select(n => Login("С историей " + n) with { Text = Noisy(60 + n, 3500) }).ToList();
        Save([modem, bank, mail, small, .. noted, .. Enumerable.Range(0, 137).Select(n => Login("Запись " + n) with { Text = Noisy(100 + n, 150) }),
            File1("Журнал работ.txt", work, 624, 4), File1("Домашняя сеть.txt", notes, 184, 5), .. Enumerable.Range(0, 12).Select(n => File1($"Файл {n}.txt", notes, 8, 40 + n))]);
        // 2 versions take the four attachments away, 35 more change the passwords of 7 entries with long notes.
        Save(bank with { Attachments = [bank.Attachments.Single(file => file.Name == "договор.pdf")] }, mail with { Attachments = [mail.Attachments.Single(file => file.Name == "скан.png")] });
        for (int n = 0; n < 5; n++) Save([.. noted.Select(item => item with { Password = "Fictional-changed-" + n })]);
        Assert(vault.FormerVersions == 37, "the demo vault has " + vault.FormerVersions);
        return path;
    }

    public void Run()
    {
        var languages = ((Array)window.GetType().GetField("Languages", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Length;
        var layoutBefore = Get("layout");
        Call("SetCompact", false);
        // Without an open vault the settings have nothing to say about its size.
        Assert(Get("session") is null, "a vault is open before the test");
        OpenSettings();
        Assert(LookButton is null && !SettingsText.Contains("Размер хранилища"), "the row is shown without a vault");
        Call("CloseSettings");

        string path = MakeDemo(out string router);
        // Three previous copies next to the vault, one file of another vault and a copy in another folder.
        foreach (int n in new[] { 3, 5, 7 }) File.Copy(path, Path.Combine(root, $"demo-vault_v{n}.kdbx"));
        File.Copy(path, Path.Combine(root, "another-vault_v2.kdbx"));
        string copies = Directory.CreateDirectory(Path.Combine(root, "Копии")).FullName;
        using (var vault = VaultSession.Open(path, password))
        {
            Set("layout", ((WindowLayout)layoutBefore!) with { KeepCopy = true, CopyFolder = copies, Copies = VaultCopyList.Empty.With(VaultCopying.Write(new(vault.FilePath, copies), vault.Image)) });
            Set("session", vault); Call("EnterWorkspace");
            byte[] before = File.ReadAllBytes(path);

            // ----- The row in the settings and the window as it opens -----
            OpenSettings();
            Assert(LookButton is { Content: "Посмотреть" } && SettingsText.Contains("Хранилище|Размер хранилища|" + Megabytes(vault.FileSize)), "the row in the settings: " + SettingsText);
            Control<ScrollViewer>("SettingsScroll").ScrollToBottom();
            Draw("size-settings");
            Open();
            Assert(IsOpen && (int)Call("get_PendingCount")! == 0, "it did not open or has made an unsaved edit");
            Draw("size-1-attachments");
            AssertFits("wide");
            Assert(Part<TextBlock>("Total").Text == Megabytes(vault.FileSize) && Part<TextBlock>("VaultFile").Text == "demo-vault.kdbx", "the head: " + Text);
            Assert(Text.Contains("видео-инструкция.mp4 Роутер|5,2 МБ") && Text.Contains("договор.pdf Банк Demo|2,1 МБ") && Text.Contains("скан.png Почта Example|1,4 МБ") && Text.Contains("ещё 6 вложений|1,1 МБ"), "attachments: " + Text);
            Assert(Inside<ToggleButton>(Part<StackPanel>("Rows")).Select(row => Shown(Inside<TextBlock>((Grid)row.Content).First())).SequenceEqual(Parts), "the order of the rows: " + Text);
            Assert(RowTexts("История")[1] == "3,1 МБ" || RowTexts("История")[1] == "3,0 МБ", "the history: " + string.Join("|", RowTexts("История")));
            var bar = Part<Grid>("Bar");
            Assert(bar.Children.Count == 5 && bar.Children.Cast<Border>().All(part => part.ActualWidth >= 4) && ((Border)bar.Children[0]).ActualWidth > bar.ActualWidth / 2, "the bar");
            Assert(((ToolTip)((Border)bar.Children[1]).ToolTip).Content is string tip && tip == $"История: {RowTexts("История")[1]}, {RowTexts("История")[2]}", "the tip over the bar");
            Assert(Text.Contains("Ещё на диске|Предыдущие копии хранилища 3 файла, та же папка|" + Megabytes(3 * new FileInfo(path).Length) + "|Копия на другом носителе " + copies + "|" + Megabytes(vault.FileSize)), "also on the disk: " + Text);

            // The mouse over a row marks it in the bar as well.
            Call2("Mark", SizePart.Files);
            Draw("size-2-hover");
            Assert(((Border)bar.Children[2]).Opacity == 1 && ((Border)bar.Children[0]).Opacity < 0.5 && Row("Файлы").Tag as string == "On" && Row("Записи").Tag is null, "the mark of the mouse");
            Call2("Mark", (SizePart?)null);
            Assert(bar.Children.Cast<Border>().All(part => part.Opacity == 1), "the mark stays");

            // One row is open at a time; the bar opens it too.
            Click(Row("Файлы")); Draw("size-3-files");
            Assert(Text.Contains("Журнал работ.txt Работа|") && Text.Contains("Домашняя сеть.txt Заметки|") && Text.Contains("ещё 11 файлов|") && !Text.Contains("видео-инструкция"), "text files: " + Text);
            Click(Row("Записи")); Draw("size-4-entries");
            Assert(Text.Contains("148 записей названия, логины, пароли, заметки|"), "entries: " + Text);
            Click(Row("Остальное"));
            Assert(Text.Contains("Папки, коды OTP, список действий|"), "the rest: " + Text);
            Click(Row("Остальное"));
            Assert(Row("Остальное").IsChecked == false && !Text.Contains("Папки, коды"), "a second click does not close the row");
            ((Border)bar.Children[1]).RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Draw("size-5-history");
            Assert(Text.Contains("Старые вложения 4 файла|2,9 МБ") && Text.Contains("Старые пароли и тексты 37 версий|"), "the history: " + Text);

            // ----- Deleting the history: a question, then an unsaved edit -----
            string gone = RowTexts("История")[1];
            Click(Named("Удалить историю")); Draw("size-6-question");
            AssertFits("the question");
            Assert(Part<TextBlock>("QuestionTitle").Text == "Удалить 37 прежних версий?" && Part<TextBlock>("QuestionText").Text ==
                $"Это нельзя отменить. Хранилище станет меньше на {gone}, когда вы нажмёте «Сохранить». В предыдущих копиях хранилища старые пароли останутся.", "the question: " + Text);
            ((dynamic)new Poke(Size)).Back();
            Assert(IsOpen && Part<Border>("Question").Visibility == Visibility.Collapsed && (int)Call("get_PendingCount")! == 0, "Escape does not close the question only");
            Click(Named("Удалить историю")); Click(Part<Button>("KeepButton"));
            Assert(Part<Border>("Question").Visibility == Visibility.Collapsed && Text.Contains("37 версий"), "“Keep” deletes");
            Click(Named("Удалить историю")); Click(Part<Button>("ForgetButton")); Draw("size-7-forgotten");
            Assert((int)Call("get_PendingCount")! == 1 && File.ReadAllBytes(path).SequenceEqual(before), "the deletion is not an unsaved edit or the file has changed");
            string promised = Part<TextBlock>("Total").Text;
            Assert(!Text.Contains("|История|") && promised != Megabytes(vault.FileSize) && Part<TextBlock>("Note").Text == "История удалится, когда вы нажмёте «Сохранить» в главном окне. Размер показан уже без неё." &&
                Inside<ToggleButton>(Part<StackPanel>("Rows")).All(row => row.IsChecked != true), "after the deletion: " + Text);
            Click(Part<Button>("CloseButton"));
            Assert(!IsOpen && SettingsText.Contains("Размер хранилища|" + promised) && Part<StackPanel>("Rows").Children.Count == 0, "the settings do not show the new size, or the closed window keeps the names: " + SettingsText);
            Open();
            Assert(Part<TextBlock>("Total").Text == promised && !Text.Contains("|История|"), "opened again: " + Text);

            // ----- "Open": both windows close and the entry is shown -----
            Click(Row("Вложения")); Click(Named("Открыть"));
            Assert(!IsOpen && Control<Grid>("SettingsOverlay").Visibility == Visibility.Collapsed && Control<TextBox>("TitleField").Text == "Роутер", "“Open” does not show the entry: " + Control<TextBox>("TitleField").Text);

            // An unsaved deletion of an item: it is still in the file and opens in the basket. Other edits are named.
            Call("ClearPending"); Call("ShowItem", router); Call("DeleteOpenItem");
            OpenSettings(); Open();
            Assert(Text.Contains("видео-инструкция.mp4 Роутер|5,2 МБ|договор.pdf") && Part<TextBlock>("Note").Text == "Несохранённые правки здесь не учтены.", "an item deleted before the save: " + Text);
            Assert(Inside<Button>(Part<StackPanel>("Rows")).Count(button => IsSeen(button) && button.Content as string == "Открыть") == 3, "an item of the basket cannot be opened");
            Click(Named("Открыть"));
            Assert(!IsOpen && (string)Get("folderId")! == "basket" && Control<TextBlock>("OldTitle").Text == "Роутер", "“Open” does not show a deleted item in the basket");
            Call("ClearPending"); Call("RefreshLists"); Call("ShowDraft");
            Call("CloseVaultSize"); Call("CloseSettings");

            // ----- Languages, wide and narrow -----
            for (int index = 0; index < languages; index++)
            {
                Call("SetLanguage", index);
                foreach (int size in index == 0 ? new[] { 1164, 444, 380 } : [1164, 380])
                {
                    width = size;
                    OpenSettings(); Open();
                    foreach (int row in new[] { 0, 1, 2, 3, 4 })
                    {
                        if (row > 0) Click(Inside<ToggleButton>(Part<StackPanel>("Rows")).ElementAt(row));
                        Draw(row < 2 ? $"size-language-{index}-{size}-{row}" : null);
                        AssertFits($"language {index}, width {size}, row {row}");
                        string text = new[] { "видео-инструкция.mp4", "договор.pdf", "скан.png", "Роутер", "Банк Demo", "Почта Example", "Журнал работ.txt", "Домашняя сеть.txt", "Работа", "Заметки", "Копии", "Файл" }.Aggregate(Text, (all, own) => all.Replace(own, ""));
                        for (int n = 0; n < 12; n++) text = text.Replace($" {n}.txt", "");
                        Assert(index == 0 || !text.Any(letter => letter is >= 'А' and <= 'я'), $"not translated into language {index}: {text}");
                    }
                    Click(Inside<ToggleButton>(Part<StackPanel>("Rows")).ElementAt(1));
                    Click(Inside<Button>(Part<StackPanel>("Rows")).Single(button => IsSeen(button) && button.HorizontalAlignment == HorizontalAlignment.Left));
                    Draw(size == 380 ? $"size-language-{index}-question" : null);
                    AssertFits($"language {index}, width {size}, the question");
                    Assert(index == 0 || !(Part<TextBlock>("QuestionTitle").Text + Part<TextBlock>("QuestionText").Text).Any(letter => letter is >= 'А' and <= 'я'), "the question is not translated: " + index);
                    Click(Part<Button>("KeepButton"));
                    Call("CloseVaultSize"); Call("CloseSettings");
                }
            }
            Call("SetLanguage", 0);

            // A disk that is not there: said instead of the size.
            width = 1164;
            var absent = Path.Combine(root, "нет такой папки");
            Set("layout", ((WindowLayout)Get("layout")!) with { CopyFolder = absent, Copies = VaultCopyList.Empty.With(new VaultCopy(vault.FilePath, absent, "demo-vault.kdbx", 1, DateTime.UtcNow, new string('A', 64))) });
            OpenSettings(); Open();
            Assert(Text.Contains("Копия на другом носителе " + absent + "|папка не найдена"), "a missing folder: " + Text);
            // The vault is closed from the keyboard with both windows open.
            Await((Task)Call("LockVault")!);
            Assert(!IsOpen && Get("session") is null && Get("counted") is null, "closing the vault keeps the window or what was counted");
        }
        Set("layout", layoutBefore);

        // ----- An empty vault, one huge attachment, a shared one -----
        using (var vault = TestVault.Create(Path.Combine(root, "size-empty.kdbx"), password))
        {
            Set("session", vault); Call("EnterWorkspace");
            OpenSettings(); Open(); Draw("size-8-empty");
            Assert(Inside<ToggleButton>(Part<StackPanel>("Rows")).Count() == 1 && RowTexts("Остальное")[2] == "100%" && Part<Border>("DiskBox").Visibility == Visibility.Collapsed && Row("Остальное").IsChecked == true, "an empty vault: " + Text);
            // While a large vault is still being counted: the size of the file is known at once.
            Size.GetType().GetMethod("Begin")!.Invoke(Size, ["512,0 МБ", "size-empty.kdbx"]); Size.GetType().GetMethod("ShowCounting")!.Invoke(Size, null); Draw("size-8-counting");
            Assert(Text == "Размер хранилища|512,0 МБ|size-empty.kdbx|Считаем, что занимает место…", "while counting: " + Text);
            Call("CloseVaultSize"); Call("CloseSettings");
            var file = Attached("видео с очень длинным названием без пробелов-" + new string('ы', 90) + ".mp4", 70, 6000);
            var items = Enumerable.Range(0, 4).Select(n => new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, n == 1 ? "" : "Запись " + n, "demo") { Attachments = [file] }).ToList();
            vault.SaveItems(items);
            Call("ClearPending"); Call("RefreshLists"); Call("ShowDraft");
            foreach (int size in new[] { 1164, 380 })
            {
                width = size;
                OpenSettings(); Open(); Draw("size-9-shared-" + size);
                AssertFits("a long name, width " + size);
                Assert(Text.Contains("Запись 0, Новая запись +2|5,9 МБ") && RowTexts("Вложения")[1] == "5,9 МБ" && RowTexts("Остальное")[2] == "<1%", "a shared attachment: " + Text);
                Call("CloseVaultSize"); Call("CloseSettings");
            }
            width = 1164;
            Await((Task)Call("LockVault")!);
        }
        Set("layout", layoutBefore);
        Draw("size-done");
        Console.WriteLine("PASS vault size window: settings row, bar, rows, question, unsaved deletion, opening an entry, copies on the disk, 10 languages, narrow window, empty and shared");
    }

    private void Call2(string name, object? part) => Size.GetType().GetMethod(name, Hidden)!.Invoke(Size, [part]);
    private static string Megabytes(long bytes) => (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("ru")) + " МБ";

    /// <summary>Calls methods of an internal class of the program.</summary>
    private sealed class Poke(object target) : System.Dynamic.DynamicObject
    {
        public override bool TryInvokeMember(System.Dynamic.InvokeMemberBinder binder, object?[]? args, out object? result)
        { result = target.GetType().GetMethod(binder.Name, Hidden)!.Invoke(target, args); return true; }
    }
}
