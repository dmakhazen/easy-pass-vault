using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

internal static class Program
{
    [STAThread]
    // (nothing)            every part, one after another, in one process
    // --list               the names of the parts
    // --part name          this part alone, as scripts/Test.ps1 runs them: each in its own process, several at once
    // folder --only word   the parts with this word in the name; the folder for vaults and pictures may be left out
    private static int Main(string[] args)
    {
        // The folder for vaults and pictures may be given: outside the project no other program holds the new files for a moment.
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string root = TestParts.Folder(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : ".artifacts/ui-tests");
        Directory.CreateDirectory(root);
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var assembly = Assembly.LoadFrom(Path.GetFullPath("src/EasyPassVault.App/bin/Debug/net10.0-windows/win-x64/easy-pass-vault.dll"));
            var app = NoWindow.Start(assembly);
            var window = (Window)Activator.CreateInstance(assembly.GetType("EasyPassVault.App.MainWindow")!)!;
            int languageCount = ((Array)window.GetType().GetField("Languages", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Length;
            var sortButton = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("SortByDate");
            var lockLabel = (TextBlock)window.FindName("LockLabel");
            void SetLanguage(int index) =>
                window.GetType().GetMethod("SetLanguage", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [index]);
            var translatedLabels = new HashSet<string>();
            var closeLabels = new HashSet<string>();
            for (int index = 0; index < languageCount; index++)
            {
                SetLanguage(index);
                if (sortButton.Content is string label) translatedLabels.Add(label);
                closeLabels.Add(lockLabel.Text);
            }
            if (languageCount != 10 || translatedLabels.Count < 9 || closeLabels.Count != 10)
                throw new Exception("Language selection did not update the order of the list or the close button");
            SetLanguage(0);
            if (lockLabel.Text != "Закрыть хранилище") throw new Exception("The lock button was not renamed");
            if (((FrameworkElement)window.FindName("MenuButton")).Visibility != Visibility.Visible ||
                (string)((MenuItem)window.FindName("SettingsMenuItem")).Header != "Настройки" ||
                ((MenuItem)window.FindName("ExportMenuItem")).Visibility == Visibility.Visible)
                throw new Exception("The start screen must offer the settings and nothing vault-specific");
            var appVersion = assembly.GetName().Version!;
            var versionItem = (MenuItem)window.FindName("AppVersionItem");
            if (versionItem.Visibility != Visibility.Visible || !versionItem.IsEnabled ||
                versionItem.Header as string != $"Версия {appVersion.Major}.{appVersion.Minor:D2}")
                throw new Exception("The menu does not show the version of the program");
            // Bindings between elements are settled while the window still holds them; later they would not find each other.
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            NoWindow.Check();
            ThemeAudit.Begin();
            // Render the application's own visual tree offscreen. No desktop screenshot or UI control.
            var view = (FrameworkElement)window.Content;
            window.Content = null;
            view.Resources.MergedDictionaries.Add(window.Resources);
            object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
            object? Get(string name) => window.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window);
            void Click(UIElement button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent, i);
                    if (child is T match) yield return match;
                    foreach (var nested in Descendants<T>(child)) yield return nested;
                }
            }
            void Set(string name, object? value) => window.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, value);
            T Control<T>(string name) => (T)window.FindName(name);
            void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
            T Await2<T>(Task<T> task) { Await(task); return task.Result; }
            void Await(Task task)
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
            RenderTargetBitmap Capture(string name)
            {
                int width = (bool)window.GetType().GetField("compact", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)! ? 444 : 1164;
                // Let item lists regenerate their rows first, as the running app does between frames.
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                void Lay() { view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); }
                Lay(); FontFit.Look(view, name, Lay);
                var bitmap = new RenderTargetBitmap(width, 721, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
                return bitmap;
            }
            FontFit.AfterChange = () => Call("FitToFont");
            Color PixelAt(RenderTargetBitmap bitmap, Point point)
            {
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), pixel, 4, 0);
                return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
            }
            // A point of the text box in the rendered frame: on the right end of the given line (no text there).
            Point LineEndPoint(TextBox box, int index, bool middle)
            {
                Rect line = box.GetRectFromCharacterIndex(index);
                double y = middle ? Math.Floor(line.Top + line.Height / 2) : line.Top + 3;
                return box.TranslatePoint(new Point(box.ActualWidth - 30, y), view);
            }
            var bandColor = Color.FromRgb(0xD5, 0xE6, 0xDB);
            var ruleColor = Color.FromRgb(0xA9, 0xB9, 0xAF);
            void AssertMarkupFrame(string name, string text)
            {
                var box = Control<TextBox>("TextField");
                var frame = Capture(name);
                var shown = (System.Collections.IEnumerable)Get("markupView")!.GetType().GetProperty("Shown", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Get("markupView"))!;
                Assert(shown.Cast<object>().Count() == TextMarkup.Parse(text).Count && shown.Cast<object>().All(mark => (bool)mark.GetType().GetField("Item2")!.GetValue(mark)!),
                    "Headings and separators are not all drawn with hidden marks without a caret: " + name);
                foreach (var line in TextMarkup.Parse(text))
                {
                    var color = PixelAt(frame, LineEndPoint(box, line.Start, line.Kind == MarkupKind.Separator));
                    Assert(color == (line.Kind == MarkupKind.Heading ? bandColor : ruleColor),
                        $"No {line.Kind} drawn in {name} at {line.Start}: {color}");
                }
            }
            // Errors are collected instead of shown: a window would wait for somebody at the screen.
            var errors = new List<string>();
            Set("reportError", (Action<string>)(text => { errors.Add(text); Console.WriteLine("Reported by the program: " + text); }));
            // Settings (recent files) go to the test folder, never next to the test runner.
            Set("layoutPath", Path.Combine(root, WindowLayout.FileName));
            // The clipboard, the browser and Explorer are replaced: the checks never touch the real ones.
            string? copied = null;
            bool clipboardBusy = false;
            Uri? opened = null;
            Set("writeClipboard", (Action<string>)(text =>
            {
                if (clipboardBusy) throw new System.Runtime.InteropServices.COMException("Synthetic busy clipboard");
                copied = text;
            }));
            Set("openInBrowser", (Action<Uri>)(uri => opened = uri));
            var status = Control<TextBlock>("Status");
            Set("clearClipboard", (Action)(() => copied = null)); Set("clipboardText", (Func<string?>)(() => null)); Set("clipboardPicture", (Func<BitmapSource?>)(() => null)); Set("clipboardFiles", (Func<string[]?>)(() => null));
            Set("showInExplorer", (Action<string>)(_ => { }));
            // The mouse of whoever works at the computer is not a use of the program under test.
            Set("mousePlace", (Func<Point?>)(() => null));
            // No dialog comes to the screen: one that a check did not expect is a mistake, not a window that waits for somebody. GitHub is not asked.
            foreach (string dialog in new[] { "confirm", "confirmDropping", "askYesNo", "showPrompt", "showNewVault", "chooseVaultFolder", "tellNewer", "showVersionsWindow", "showAttachmentWindow", "pickAttachmentFiles", "pickAttachmentTarget", "pickImportFile", "pickOtpPicture", "chooseFolder", "chooseCopyFolder" })
            {
                var type = window.GetType().GetField(dialog, BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType; var invoke = type.GetMethod("Invoke")!;
                Set(dialog, System.Linq.Expressions.Expression.Lambda(type, System.Linq.Expressions.Expression.Throw(System.Linq.Expressions.Expression.Constant(new InvalidOperationException("A dialog nobody answers: " + dialog)), invoke.ReturnType),
                    invoke.GetParameters().Select(argument => System.Linq.Expressions.Expression.Parameter(argument.ParameterType))).Compile());
            }
            // What is told at the first opening would lie over every new vault: only its own checks (FirstOpeningTests) turn it on. Pictures are finished at once.
            Assert((bool)Get("introduces")!, "The program does not tell anything at the first opening"); Set("introduces", false); Set("picturesMove", (Func<bool>)(() => false));
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(new UpdateSource(new Uri("http://127.0.0.1:1/none"), _ => true), "", TimeSpan.FromSeconds(3))));
            Control<TextBox>("Search").TextChanged += (_, _) => { if (Ui.WaitsForSearch) Await((Task)Get("formerTask")!); };
            Assert(new WindowLayout() is { VersionInFileName: true, KeepPastFiles: true, PastFiles: 3 }, "The version in the name or past files are off by default");
            Set("layout", new WindowLayout { KeepPastFiles = false, VersionInFileName = false }); // Past files have checks of their own below.
            Call("UpdateWelcome");
            Assert(Control<FrameworkElement>("WelcomeIntro").Visibility == Visibility.Visible &&
                Control<FrameworkElement>("WelcomeRecent").Visibility == Visibility.Collapsed,
                "The first start screen without recent files changed");
            Capture("welcome");
            var keySource = new OffscreenSource();
            void Key(UIElement target, string handler, System.Windows.Input.Key key) =>
                Call(handler, target, new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, keySource, 0, key)
                    { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            WindowLayout CurrentLayout() => (WindowLayout)Get("layout")!;
            IEnumerable<T> LogicalDescendants<T>(DependencyObject parent) where T : DependencyObject
            {
                foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
                {
                    if (child is T match) yield return match;
                    foreach (var nested in LogicalDescendants<T>(child)) yield return nested;
                }
            }
            object Prop2(string name) => window.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            string VersionShown() => ((string)Control<Button>("VersionBadge").Content).Replace("\u200E", "");
            string StripShown() => new System.Windows.Documents.TextRange(((TextBlock)Control<Button>("ChangesStrip").Content).ContentStart, ((TextBlock)Control<Button>("ChangesStrip").Content).ContentEnd).Text.Replace("\u200E", "");
            // The settings window: a control is found by its tag.
            void OpenSettings() { Call("SettingsClick", window, new RoutedEventArgs()); view.UpdateLayout(); }
            FrameworkElement Option(string tag) => LogicalDescendants<FrameworkElement>(Control<StackPanel>("SettingsRows")).Single(element => element.Tag as string == tag);
            void Press(string tag) => Click(Option(tag));
            void Apply() => Click(Control<Button>("SettingsApply"));
            // "Language and appearance": what is chosen there acts at once.
            FrameworkElement Look(string tag) => LogicalDescendants<FrameworkElement>((StackPanel)Get("lookRows")!).Single(element => element.Tag as string == tag);
            void OpenLook() { Call("LookClick", window, new RoutedEventArgs()); view.UpdateLayout(); }
            void PickLook(string tag) { OpenLook(); Click(Look(tag)); Call("CloseLook"); }
            void Choose(params string[] tags) { OpenSettings(); foreach (string tag in tags) Press(tag); Apply(); Assert(Control<Grid>("SettingsDialogLayer").Visibility == Visibility.Collapsed && !Control<Button>("SettingsApply").IsEnabled, "Not applied: " + string.Join(" ", tags)); Click(Control<Button>("SettingsCancel")); }
            // The "⋯" menu laid out without opening it: nothing appears on the screen.
            void CaptureMenu(string name)
            {
                var menu = Control<ContextMenu>("MainMenu");
                void Lay() { menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout(); }
                Lay(); FontFit.Look(menu, name, Lay);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(menu);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
            }
            string vaultPath = Path.Combine(root, "synthetic-ui.kdbx");
            const string password = "Fictional-UI-password-482!";
            var ui = new Ui(window, view, root, password, Capture);
            // Each part stands on its own: it has its own vaults and begins with the settings of a new user, only without past files:
            // those that need them turn them on. A part of the third kind is one of the
            // functions below, between the lines of "main": the long run through the window from the first start to its closing.
            string Own(string part) => Directory.CreateDirectory(Path.Combine(root, part)).FullName; // The names of their files are alike.
            (string Name, Action Run)[] parts =
            [
                ("restore", () => RestoreTests.Run(ui)), ("undo", () => UndoTests.Run(ui)), ("fixes", () => FixesTests.Run(ui)), ("search", () => SearchTests.Run(ui)),
                ("passwords", () => { PasswordTests.Run(ui); new MasterPasswordTests(window, view, Own("master-password"), password).Run(); }), ("versions", () => HistoryTests.Run(ui)), ("seams-old", () => SeamTests.Run(ui)),
                ("start", () => { StartTests.Run(window, view, Own("start")); new FirstOpeningTests(window, view, Own("first-opening"), password).Run(); }),
                ("update", () => UpdateUiTests.Run(window, view, Own("update"))),
                ("folders", () => FolderLookTests.Run(window, view, Own("folders"))),
                ("size", () => new VaultSizeWindowTests(window, view, Own("size"), password).Run()),
                ("otp-import", () => OtpImportTests.Run(window, view, Own("otp-import"), password)),
                ("autoclose", () => AutoCloseTests.Run(window, view, Own("autoclose"), password)),
                ("basket", () => BasketTests.Run(window, view, Own("basket"))),
                ("joint", () => JointTests.Run(window, view, Own("joint"), password)),
                ("formats", () => FormatTests.Run(window, view, Own("formats"), password)),
                ("seams", () => LastSeamTests.Run(new Ui(window, view, Own("seams"), password, Capture))),
                ("l10n", () => L10nTests.Run(window, view, Own("l10n"), password)),
                ("popups", () => { new PopupTests(window, view, Own("popups"), password).Run(); new ScrollTests(window, view, Own("scroll"), password).Run(); }),
                ("themes", () => new ThemeTests(window, view, Own("themes"), password).Run()),
                ("fonts", () => new FontTests(window, view, Own("fonts"), password).Run()),
                ("changes", ChangesPart), ("saving", SavingPart), ("past-files", () => { PastFilesPart(false); PastFilesPart(true); FirstNumberPart(); }), ("label", LabelPart),
                ("history", HistoryPart), ("settings", SettingsPart), ("search-former", SearchPart), ("codes", CodesPart),
            ];
            const string longRun = "main";
            if (args is ["--list"]) { foreach (string name in parts.Select(part => part.Name).Append(longRun)) Console.WriteLine("CHECK " + name); Directory.Delete(root, recursive: true); return 0; }
            bool IsChosen(string name) => args switch { ["--part", var one] => name == one, [.., "--only", var word] => name.Contains(word), _ => true };
            if (!parts.Select(part => part.Name).Append(longRun).Any(IsChosen)) throw new Exception("There is no such part: " + args[^1]);
            var plain = new WindowLayout { KeepPastFiles = false, VersionInFileName = false }; // Past files have checks of their own.
            foreach (var part in parts.Where(part => IsChosen(part.Name)))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Set("layout", plain); Set("itemSort", plain.DefaultItemSort);
                part.Run();
                NoWindow.Check();
                Console.WriteLine($"PASS {part.Name} ({watch.Elapsed.TotalSeconds:0.0} s)");
            }
            if (!IsChosen(longRun))
            {
                FontFit.Report(Path.Combine(root, "fonts.txt")); ThemeAudit.Report(root);
                Console.WriteLine("Offscreen UI renders: " + root);
                return 0;
            }
            var longWatch = System.Diagnostics.Stopwatch.StartNew(); Set("layout", plain); Set("itemSort", plain.DefaultItemSort); Call("UpdateWelcome");
            string textOnlyPath = Path.Combine(root, "synthetic-text-only.kdbx");
            using (var textOnly = VaultSession.Create(textOnlyPath, password))
            {
                Set("session", textOnly); Call("EnterWorkspace");
                Call("Add", ItemKind.Text);
                Control<TextBox>("TitleField").Text = "Synthetic text file";
                Control<TextBox>("TextField").Text = "Synthetic saved text";
                Call("Add", ItemKind.Text);
                Assert(Control<ListBox>("ItemList").Items.Count == 1, "The first draft disappeared while adding a second file");
                Control<TextBox>("TitleField").Text = "Synthetic second file";
                Call("BackToListClick", null, new RoutedEventArgs());
                Assert(textOnly.Items.Count == 0, "Navigating saved the drafts before confirmation");
                Assert(Control<TextBlock>("EmptyEditor").Visibility == Visibility.Visible &&
                    Control<Button>("SaveButton").IsEnabled, "Global save unavailable without a selected item");
                Await((Task)Call("SaveChanges", new object?[] { null })!);
                Assert(Control<TextBlock>("SaveState").Text.StartsWith("Последнее сохранение: "), "The clean save indicator is incorrect");
                Assert(!Control<Button>("SaveButton").IsEnabled, "Save remained enabled after saving");
                Assert(textOnly.FilePath == Path.GetFullPath(textOnlyPath), "Plain save switched to another file");
                string today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                Assert(window.FindName("SaveVersionButton") is null && window.FindName("NewFileMenuItem") is null, "The second save button is still there");
                Assert(Control<MenuItem>("ExportMenuItem").Visibility == Visibility.Visible &&
                    (string)Control<MenuItem>("ExportMenuItem").Header == "Экспорт в текст", "The menu of an open vault is incomplete");
                Assert(VersionShown() == "v.2" && textOnly.Version == 2 && !CurrentLayout().VersionInFileName, "Two new files in one save did not turn v.1 into v.2, or the setting is on: " + VersionShown());
                Capture("version-wide"); CaptureMenu("menu-wide");
                byte[] previousBytes = File.ReadAllBytes(textOnlyPath);
                Choose("name");
                Assert(CurrentLayout().VersionInFileName && WindowLayoutStore.Load(Path.Combine(root, WindowLayout.FileName)).VersionInFileName, "The setting was not written at once");
                Assert(VersionShown() == "v.2", "The setting hides or changes the version");
                Await((Task)Call("SaveChanges", new object?[] { null })!);
                Assert(textOnly.FilePath == Path.GetFullPath(textOnlyPath), "A new version was created without changes");

                var list = Control<ListBox>("ItemList");
                list.SelectedItem = list.Items.Cast<VaultItem>().First();
                Assert(!Control<Button>("SaveButton").IsEnabled, "Selecting an item enabled the save button");
                Control<TextBox>("TextField").Text += "\nEdited before a new version";
                Assert(Control<Button>("SaveButton").IsEnabled && VersionShown() == "v.2 → v.3", "An edit did not enable the save button or is not in the version: " + VersionShown());
                Capture("version-wide-edited");
                Call("SetCompact", true); Capture("version-compact-edited");
                Assert(StripShown() == "v.2 → v.3   Не сохранено правок: 1 ▾" && Control<Button>("ChangesStrip").IsHitTestVisible && Control<Button>("VersionBadge").Visibility == Visibility.Collapsed, "The compact strip with an edit: " + StripShown());
                Call("SetCompact", false);
                Assert(Control<TextBlock>("SaveState").Text.StartsWith("Не сохранено правок: 1 · ") &&
                    Control<TextBlock>("SaveState").Foreground == (Brush)app.FindResource("PendingSaveForeground"),
                    "The header does not count unsaved edits in amber");
                Await((Task)Call("SaveChanges", new object?[] { null })!);
                Assert(Path.GetFileName(textOnly.FilePath) == $"synthetic-text-only_v3.kdbx" && textOnly.Version == 3 && VersionShown() == "v.3" &&
                    Control<TextBlock>("VaultName").Text == Path.GetFileName(textOnly.FilePath),
                    "Saving did not create the file with the version in its name: " + textOnly.FilePath);
                Assert(!Control<Button>("SaveButton").IsEnabled, "The save button stayed enabled after creating a new version");
                Assert(!File.Exists(textOnlyPath) && Control<TextBlock>("Status").Text == "Сохранено и проверено: v.3", "The previous file was not deleted after the check: " + Control<TextBlock>("Status").Text);
                File.WriteAllBytes(textOnlyPath, previousBytes); // The checks below need an older file next to the new one.
                Assert(CurrentLayout().RecentVaults.Select(item => (item.Path, item.Version)).SequenceEqual([(textOnly.FilePath, 3)]),
                    "The new file did not take the place of the previous one among the recent files");
                Call("SetCompact", true); Capture("version-compact");
                Assert(Control<TextBlock>("VaultName").Text == "synthetic-text-only" && Control<Button>("ChangesStrip").Visibility == Visibility.Collapsed && Control<Button>("VersionBadge").Visibility == Visibility.Visible && VersionShown() == "v.3" &&
                    Control<TextBlock>("SaveState").Text.StartsWith("Сохранено "), "The compact header without edits: " + VersionShown() + " " + Control<TextBlock>("SaveState").Text);
                Call("SetCompact", false);

                // Versions of this vault: the list, the next file, Explorer, and switching to another version.
                string? explorerPath = null;
                Set("showInExplorer", (Action<string>)(path => explorerPath = path));
                Assert(Control<MenuItem>("VersionsMenuItem").Visibility == Visibility.Visible &&
                    (string)Control<MenuItem>("VersionsMenuItem").Header == "Версии этого хранилища", "The menu has no versions item");
                var versions = (Window)Call("CreateVersionsWindow", textOnly)!;
                var versionTexts = LogicalDescendants<TextBlock>(versions).Select(block => block.Text).ToArray();
                Assert(versionTexts.Contains(Path.GetFileName(textOnly.FilePath)) && versionTexts.Count(text => text == "открыта") == 1 &&
                    versionTexts.Any(text => text.Contains("самая новая")) &&
                    versionTexts.Contains($"Следующий файл: synthetic-text-only_v4.kdbx") && versionTexts.Contains("v.3") && versionTexts.Contains("synthetic-text-only.kdbx") &&
                    versions.Title == "Версии хранилища «synthetic-text-only»", "The versions window misses the file, its marks or the next file");
                Click(LogicalDescendants<Button>(versions).Single(button => (string)button.Content == "Показать в проводнике"));
                Assert(explorerPath == textOnly.FilePath, "Explorer was not asked to select the open file");
                versions.Close();
                // Off again: the numbered file keeps its name, the version in the header grows; no next file is promised.
                Choose("name");
                string numbered = textOnly.FilePath;
                list.SelectedItem = list.Items.Cast<VaultItem>().First(); Control<TextBox>("TextField").Text += "\nEdited in the same file";
                Assert(VersionShown() == "v.3 → v.4", "The next version with the setting off: " + VersionShown());
                Await((Task)Call("SaveChanges", new object?[] { null })!);
                Assert(!CurrentLayout().VersionInFileName && textOnly.FilePath == numbered && textOnly.Version == 4 && VersionShown() == "v.4" && CurrentLayout().RecentVaults.Single().Version == 4, "With the setting off the file was renamed or the version did not grow");
                versions = (Window)Call("CreateVersionsWindow", textOnly)!; versionTexts = LogicalDescendants<TextBlock>(versions).Select(block => block.Text).ToArray(); versions.Close();
                Assert(!versionTexts.Any(text => text.StartsWith("Следующий файл")) && versionTexts.Contains("v.4") && !versionTexts.Contains("v.3"), "The versions window promises a new file or shows another number");
                // The file without a number: known to be older while its version is remembered, otherwise nothing is said.
                Set("layout", CurrentLayout() with { RecentVaults = CurrentLayout().RecentVaults.Touch(textOnlyPath, DateTime.UtcNow, 2) });
                Assert((bool)Await2((Task<bool>)Call("OpenOtherVersion", textOnlyPath)!) && Get("session") is null &&
                    Control<Grid>("Welcome").Visibility == Visibility.Visible &&
                    Control<TextBlock>("RecentName").Text == "synthetic-text-only.kdbx" &&
                    Control<TextBlock>("RecentInfo").Text.Contains("есть версия новее") &&
                    Control<PasswordBox>("RecentPassword").Password.Length == 0,
                    "Choosing another version did not close the vault and show that file on the start screen");
                Assert(VersionShown() == "" && Control<Button>("VersionBadge").Visibility == Visibility.Collapsed && Control<Button>("ChangesStrip").Visibility == Visibility.Collapsed && Control<MenuItem>("SettingsMenuItem").Visibility == Visibility.Visible, "The version stayed on the start screen, or a new vault cannot be told how to be named");
                string RecentText(int version, string path) { Set("layout", CurrentLayout() with { RecentVaults = RecentVaultList.Empty.Touch(path, DateTime.UtcNow, version) }); Set("welcomePath", null); Call("UpdateWelcome"); return Control<TextBlock>("RecentInfo").Text; }
                var keptRecent = CurrentLayout().RecentVaults;
                Assert(!RecentText(0, textOnlyPath).Contains("есть версия новее") && !RecentText(6, textOnlyPath).Contains("есть версия новее") && RecentText(2, textOnlyPath).Contains("есть версия новее") && RecentText(0, numbered).Contains("самая новая"), "A file without a number in its name is called old without a reason");
                Set("layout", CurrentLayout() with { RecentVaults = keptRecent });
                textOnlyPath = textOnly.FilePath;
                Await((Task)Call("LockVault")!);
            }
            using (var reopened = VaultSession.Open(textOnlyPath, password))
            {
                Assert(reopened.Items.Count == 2, "A draft from the batch was not saved");
                Set("session", reopened); Call("EnterWorkspace");
                Assert(Control<ListBox>("ItemList").Items.Count == 2, "The reopened vault hid its text files");
                var search = Control<TextBox>("Search");
                search.ApplyTemplate(); var searchHint = (FrameworkElement)search.Template.FindName("Empty", search);
                Assert(searchHint.Visibility == Visibility.Visible, "Empty search is missing its hint");
                search.Text = "not present";
                Assert(searchHint.Visibility == Visibility.Collapsed, "The hint overlaps the search query");
                Assert(Control<Button>("ClearSearchButton").Visibility == Visibility.Visible &&
                    Control<TextBlock>("SearchNoResults").Visibility == Visibility.Visible,
                    "Active search was not indicated");
                Assert(Control<ListBox>("ItemList").Items.Count == 0, "Search did not filter files");
                Call("ClearSearchClick", null, new RoutedEventArgs());
                Assert(searchHint.Visibility == Visibility.Visible && Control<ListBox>("ItemList").Items.Count == 2,
                    "Clearing search did not restore the hint and file");
                Await((Task)Call("LockVault")!);
            }
            using var session = VaultSession.Create(vaultPath, password);
            string parentId = session.Folders[1].Id;
            session.AddFolder("Synthetic child", parentId);
            Set("session", session); Call("EnterWorkspace");
            var tree = Control<TreeView>("FolderList");
            var rootNode = (TreeViewItem)tree.Items[0];
            Assert(tree.Items.Count == 1 && rootNode.IsExpanded && ((FolderInfo)rootNode.Tag).Id == session.Folders[0].Id,
                "Folder tree did not show one expanded root");
            var parent = rootNode.Items.Cast<TreeViewItem>().Single(node => ((FolderInfo)node.Tag).Id == parentId);
            parent.IsExpanded = true;
            var child = (TreeViewItem)parent.Items[0];
            string childId = ((FolderInfo)child.Tag).Id;
            child.IsSelected = true;
            Assert((string)Get("folderId")! == childId, "A nested folder was not selected");
            // The folder menu replaces the three buttons under the tree.
            var folderMenu = Control<ContextMenu>("FolderMenu").Items.OfType<MenuItem>().Where(item => item.Name.Length > 0).ToArray(); // Without the choice of a colour and an icon.
            Assert(folderMenu.Select(item => (string)item.Header).SequenceEqual(["Новая вложенная папка", "Переименовать", "Удалить папку"]) &&
                folderMenu[1].InputGestureText == "F2" && folderMenu[2].InputGestureText == "Del",
                "The folder menu does not have its three actions");
            Assert(window.FindName("DeleteFolderButton") is null && Control<Button>("AddFolderButton").Content?.ToString() == "+ Новая папка",
                "The buttons under the folder tree were not reduced to New folder");
            var deleteFolder = Control<MenuItem>("FolderMenuDelete");
            Assert(Control<MenuItem>("FolderMenuRename").IsEnabled && folderMenu[0].IsEnabled, "A selected folder cannot be renamed from the menu");
            Control<TextBox>("Search").Text = "nonmatching query";
            Assert(deleteFolder.IsEnabled, "An empty folder could not be deleted with an active search");
            parent.IsSelected = true;
            Assert(!deleteFolder.IsEnabled && deleteFolder.ToolTip?.ToString()?.Contains("подпапки") == true,
                "Search made a folder with a child look deletable");
            Control<TextBox>("Search").Clear();
            rootNode.IsSelected = true;
            Assert(!deleteFolder.IsEnabled && deleteFolder.ToolTip?.ToString() == "Корневую папку удалить нельзя." &&
                !Control<MenuItem>("FolderMenuRename").IsEnabled, "The vault root can be renamed or deleted from the menu");
            Call("SelectFolder", "");
            Assert(!deleteFolder.IsEnabled && !folderMenu[0].IsEnabled, "The folder menu is active without a selected folder");

            // One-click copy.
            var copyLogin = Control<Button>("CopyLoginButton");
            var copyPassword = Control<Button>("CopyPasswordButton");
            var copySite = Control<Button>("CopySiteButton");
            var openSite = Control<Button>("OpenSiteButton");
            Call("Add", ItemKind.Login);
            Assert(!copyLogin.IsEnabled && !copyPassword.IsEnabled && !copySite.IsEnabled && !openSite.IsEnabled,
                "Copy buttons are enabled for empty values");
            Click(copyPassword);
            Assert(copied is null, "An empty value was copied");
            Control<TextBox>("TitleField").Text = "Почта Example";
            Control<TextBox>("LoginField").Text = "demo@example.com";
            Assert(copyLogin.IsEnabled && !copyPassword.IsEnabled && !copySite.IsEnabled, "Only the filled field may be copied");
            Control<PasswordBox>("PasswordField").Password = "Fictional-UI-secret";
            Control<TextBox>("SiteField").Text = "example.com";
            Assert(copyPassword.IsEnabled && copySite.IsEnabled && !openSite.IsEnabled &&
                openSite.ToolTip?.ToString()?.Contains("https://") == true, "A site without http(s) can be opened");
            Control<TextBox>("SiteField").Text = "https://example.com";
            Assert(openSite.IsEnabled && openSite.ToolTip is null, "A valid https address cannot be opened");
            Click(copyPassword);
            Assert(copied == "Fictional-UI-secret" && status.Text == "Пароль скопирован", "The unsaved password of the draft was not copied");
            Click(copyLogin);
            Assert(copied == "demo@example.com" && status.Text == "Логин скопирован", "The login was not copied");
            Click(copySite);
            Assert(copied == "https://example.com" && status.Text == "Адрес скопирован", "The site was not copied");
            Click(openSite);
            Assert(opened?.AbsoluteUri == "https://example.com/", "The site was not passed to the browser");
            clipboardBusy = true; copied = null;
            Click(copyPassword);
            Assert(copied is null && status.Text.StartsWith("Буфер обмена занят") && !status.Text.Contains("Fictional"),
                "A busy clipboard was not reported in the status line");
            clipboardBusy = false;
            Assert(Control<Button>("SaveButton").IsEnabled, "Save disabled for nonempty draft");
            Assert(session.Items.Count == 0, "Typing saved automatically");
            Await((Task)Call("SaveChanges", new object?[] { null })!);
            Assert(session.Items.Count == 1, "Save did not persist login");
            Assert(Control<TextBlock>("SaveState").Text.StartsWith("Последнее сохранение: "), "Save state incorrect");
            Assert(!(bool)Prop2("Dirty"), "Revert enabled without edits");
            Assert(window.WindowState == WindowState.Normal, "The app opens maximized");
            // Reserve room for the title bar and resize borders in this offscreen layout.
            var defaultViewport = new Size(window.Width - 20, window.Height - 50);
            foreach (var size in new[] { new Size(950, 640), new Size(1600, 900), defaultViewport })
            {
                view.Measure(size);
                view.Arrange(new Rect(new Point(), size));
                view.UpdateLayout();
            }
            // The fields up to the note fit; the attachments section below them may scroll.
            var editorScroll = Control<ScrollViewer>("EditorScroll");
            var textHost = Control<Grid>("TextHost");
            Assert(textHost.TranslatePoint(new Point(0, textHost.ActualHeight), editorScroll).Y <= editorScroll.ViewportHeight,
                "Entry fields did not fit at the default window size");
            Capture("login-editor");

            // Password generator: "Use in entry" puts the password into the draft like typing does; nothing is saved.
            Assert(Control<Button>("GeneratePasswordButton") is { Visibility: Visibility.Visible, IsEnabled: true } generatorButton &&
                LogicalDescendants<Button>(Control<StackPanel>("LoginFields")).All(button => button != generatorButton),
                "The generator button must be in the header, enabled for an open entry, and no longer in the password row");
            Assert(Control<StackPanel>("TextTools").Visibility == Visibility.Visible, "The note of an entry has no heading and separator buttons");
            var generator = (Window)Call("CreateGeneratorWindow")!;
            string generated = (string)generator.GetType().GetProperty("Password")!.GetValue(generator)!;
            var applyGenerated = (Button)generator.GetType().GetProperty("ApplyButton", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(generator)!;
            Assert(generated.Length == 20 && applyGenerated.IsEnabled && !Control<Button>("SaveButton").IsEnabled,
                "The generator did not open with a 20-character password");
            var generatorView = (FrameworkElement)generator.Content;
            void LayGenerator() { generatorView.Measure(new Size(444, double.PositiveInfinity)); generatorView.Arrange(new Rect(0, 0, 444, generatorView.DesiredSize.Height)); generatorView.UpdateLayout(); }
            LayGenerator(); FontFit.Look(generatorView, "generator", LayGenerator);
            var generatorFrame = new RenderTargetBitmap(444, (int)Math.Ceiling(generatorView.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
            generatorFrame.Render(generatorView);
            var generatorEncoder = new PngBitmapEncoder(); generatorEncoder.Frames.Add(BitmapFrame.Create(generatorFrame));
            using (var file = File.Create(Path.Combine(root, "generator.png"))) generatorEncoder.Save(file);
            Click(applyGenerated);
            Assert(Control<PasswordBox>("PasswordField").Password == generated && Control<Button>("SaveButton").IsEnabled &&
                (bool)Prop2("Dirty") && status.Text == "Пароль подставлен. Сохраните запись.",
                "The generated password did not become an unsaved change of the draft");
            Assert(session.GetItem(session.Items.Single().Id).Password == "Fictional-UI-secret", "Using a generated password saved the vault");            Assert((string)applyGenerated.Content == "Подставить в пароль", "The generator did not name the password field as the destination");
            // With the caret in the note the password goes into the note at the caret; the password field is left alone.
            {
                var note = Control<TextBox>("TextField");
                string noteBefore = note.Text;
                note.Text = "Synthetic note: ";
                note.Select(note.Text.Length, 0);
                note.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, note) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
                var noteGenerator = (Window)Call("CreateGeneratorWindow")!;
                string notePassword = (string)noteGenerator.GetType().GetProperty("Password")!.GetValue(noteGenerator)!;
                var noteApply = (Button)noteGenerator.GetType().GetProperty("ApplyButton", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(noteGenerator)!;
                Assert((string)noteApply.Content == "Вставить в заметку", "The generator did not name the note as the destination");
                Click(noteApply);
                Assert(note.Text == "Synthetic note: " + notePassword && note.CaretIndex == note.Text.Length &&
                    Control<PasswordBox>("PasswordField").Password == generated && status.Text == "Пароль вставлен в заметку. Сохраните запись.",
                    "The generated password was not inserted into the note at the caret");
                note.Text = noteBefore;
                var passwordBox = Control<PasswordBox>("PasswordField");
                passwordBox.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, passwordBox) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            }
            var noSets = (Window)Call("CreateGeneratorWindow")!;
            var boxes = LogicalDescendants<CheckBox>(noSets).ToArray();
            Assert(boxes.Length == 5, "The generator must have five options");
            foreach (var box in boxes.Take(4)) box.IsChecked = false;
            var noSetsApply = (Button)noSets.GetType().GetProperty("ApplyButton", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(noSets)!;
            Assert(!noSetsApply.IsEnabled && (string)noSets.GetType().GetProperty("Password")!.GetValue(noSets)! == "",
                "Use in entry is enabled without character sets");
            boxes[0].IsChecked = true;
            ((System.Windows.Controls.Primitives.RangeBase)LogicalDescendants<Slider>(noSets).Single()).Value = 33;
            noSets.Close();
            Assert(CurrentLayout().Generator == new PasswordOptions { Length = 33, Lower = false, Digits = false, Symbols = false },
                "The generator settings were not remembered");
            Assert(!System.Text.Json.JsonSerializer.Serialize(CurrentLayout()).Contains(generated, StringComparison.Ordinal),
                "The settings hold the generated password");
            Set("layout", CurrentLayout() with { Generator = new PasswordOptions() });
            Control<TextBox>("TitleField").Text = "Изменённый черновик";
            Assert((bool)Prop2("Dirty"), "Revert disabled with unsaved edits");
            Call("RevertClick", null, new RoutedEventArgs());
            Assert(Control<TextBox>("TitleField").Text == "Почта Example", "Revert failed");
            Assert(!Control<Button>("SaveButton").IsEnabled, "Save remained enabled after reverting the only change");
            Call("Add", ItemKind.Text);
            Assert(!Control<Button>("SaveButton").IsEnabled, "Save was enabled for a blank draft");
            Call("BackToListClick", null, new RoutedEventArgs());
            Assert(session.Items.Count == 1, "Blank draft retained");
            Call("Add", ItemKind.Text);
            Control<TextBox>("TitleField").Text = "Домашняя сеть.txt";
            Control<TextBox>("TextField").Text = "Вымышленная заметка\n\nИмя сети: Example Home\nРоутер: demo-router";
            Await((Task)Call("SaveChanges", new object?[] { null })!);
            Assert(session.Items.Count == 2, "Text file not saved");
            Assert(Control<StackPanel>("LoginFields").Visibility == Visibility.Collapsed, "Login fields visible for text");
            Assert(Control<TextBox>("TextField").VerticalContentAlignment == VerticalAlignment.Top,
                "Text contents were not aligned to the top");
            var textItem = session.Items.Single(item => item.Kind == ItemKind.Text);
            Call("MoveItemDraft", textItem.Id, childId);
            Assert(session.GetItem(textItem.Id).FolderId == textItem.FolderId &&
                Control<Button>("SaveButton").IsEnabled, "Moving an item should stage a change");
            Control<TextBox>("Search").Text = "nonmatching query";
            Assert((string)child.Header.GetType().GetProperty("Count")!.GetValue(child.Header)! == "", "A folder without found items has a number");
            Control<TextBox>("Search").Clear();
            Assert((string)child.Header.GetType().GetProperty("Count")!.GetValue(child.Header)! == "1", "The number of items did not come back after the search");
            Await((Task)Call("SaveChanges", new object?[] { null })!);
            Capture("text-editor");
            // The generator of the header works for a text file too: the password replaces the selection in the text.
            {
                var fileText = Control<TextBox>("TextField");
                string fileBefore = fileText.Text;
                fileText.Select(0, 11);
                var fileGenerator = (Window)Call("CreateGeneratorWindow")!;
                string filePassword = (string)fileGenerator.GetType().GetProperty("Password")!.GetValue(fileGenerator)!;
                var fileApply = (Button)fileGenerator.GetType().GetProperty("ApplyButton", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fileGenerator)!;
                Assert(Control<Button>("GeneratePasswordButton").IsEnabled && (string)fileApply.Content == "Вставить в текст",
                    "The generator is not offered for a text file");
                Click(fileApply);
                Assert(fileText.Text == filePassword + fileBefore[11..] && fileText.CaretIndex == filePassword.Length &&
                    Control<Button>("SaveButton").IsEnabled && status.Text == "Пароль вставлен в текст. Сохраните файл.",
                    "The generated password did not replace the selection in the file text");
                Assert(session.GetItem(session.Items.Single(item => item.Kind == ItemKind.Text).Id).Text == fileBefore, "Inserting a password saved the vault");
                fileText.Undo();
                Assert(fileText.Text == fileBefore && !Control<Button>("SaveButton").IsEnabled, "Ctrl+Z did not remove the inserted password");
            }
            // "Heading" and "Separator" edit the text as typing does: unsaved draft, Ctrl+Z, the caret's line.
            var textField = Control<TextBox>("TextField");
            string savedText = textField.Text;
            textField.CaretIndex = 3;
            Call("HeadingClick", null, new RoutedEventArgs());
            Assert(textField.Text == "# " + savedText && Control<Button>("SaveButton").IsEnabled &&
                ((VaultItem)Get("draft")!).Text == textField.Text && textField.CaretIndex == 5, "Heading did not mark the caret's line");
            textField.Undo();
            Assert(textField.Text == savedText && !Control<Button>("SaveButton").IsEnabled, "Ctrl+Z did not undo the heading in one step");
            textField.Redo();
            Assert(textField.Text == "# " + savedText, "Redo did not restore the heading");
            textField.CaretIndex = textField.Text.IndexOf("Имя сети", StringComparison.Ordinal) + 2;
            Call("DividerClick", null, new RoutedEventArgs());
            string marked = "# Вымышленная заметка\n\nИмя сети: Example Home\n---\nРоутер: demo-router";
            Assert(textField.Text == marked && textField.CaretIndex == marked.IndexOf("Роутер", StringComparison.Ordinal),
                "Separator was not inserted after the caret's line");
            textField.CaretIndex = 4;
            Call("HeadingClick", null, new RoutedEventArgs());
            Assert(textField.Text == marked[2..], "Heading was not removed from a heading line");
            textField.Undo();
            Assert(textField.Text == marked, "Ctrl+Z did not bring the heading back");
            AssertMarkupFrame("text-markup", marked);
            Call("RevertClick", null, new RoutedEventArgs());
            Assert(textField.Text == savedText && !Control<Button>("SaveButton").IsEnabled, "Revert did not drop the markup edits");

            // Frame of the redesign: header height, area widths, list badges, compact view.
            var header = Control<Border>("HeaderBar");
            Assert(header.ActualHeight == 56, "The header is not a single 56 px row");
            Assert(Control<Border>("FoldersPane").ActualWidth == 220 && Control<Border>("ListPane").ActualWidth == 310,
                "Default area widths differ from the mockup");
            var converter = (System.Windows.Data.IValueConverter)window.Resources["ItemTitleConverter"];
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            Assert((string)converter.Convert(textItem, typeof(string), "letter", culture) == "Д" &&
                (string)converter.Convert(textItem, typeof(string), "sub", culture) == "" &&
                (string)converter.Convert(session.Items.Single(item => item.Kind == ItemKind.Login), typeof(string), "sub", culture) == "demo@example.com",
                "List rows do not show the letter badge and the second line");
            var listColumn = Control<ColumnDefinition>("ListColumn");
            listColumn.Width = new GridLength(900);
            Call("SplitterDragCompleted", null, null);
            Assert(listColumn.Width.Value == 1164 - 220 - 380, "A dragged border left no room for the editor");
            listColumn.Width = new GridLength(310);
            Call("SetCompact", true);
            Capture("compact-editor");
            Assert(Control<Border>("FoldersPane").Visibility == Visibility.Collapsed &&
                Control<Border>("ListPane").Visibility == Visibility.Collapsed &&
                Control<Grid>("EditorPane").Visibility == Visibility.Visible && Control<Grid>("EditorPane").ActualWidth == 444 &&
                Control<Button>("BackButton").Visibility == Visibility.Visible,
                "The compact view did not open the selected item in place of the list");
            string compactMarked = "# Домашний Wi-Fi\nСеть: Primer-Home\n  ---  \n# Гостевая сеть с очень длинным названием, которое переносится на вторую строку\n## не заголовок\n----\nКонец";
            Control<TextBox>("TextField").Text = compactMarked;
            AssertMarkupFrame("text-markup-compact", compactMarked);
            Call("RevertClick", null, new RoutedEventArgs());
            Assert(window.MinWidth <= 460 && window.Width == 460, "The compact window cannot be about 460 px wide");
            Call("BackToListClick", null, new RoutedEventArgs());
            Capture("compact-list");
            Assert(Control<Border>("ListPane").Visibility == Visibility.Visible && Control<Border>("ListPane").ActualWidth == 444 &&
                Control<Grid>("EditorPane").Visibility == Visibility.Collapsed,
                "Back to list did not return to the full-width list");
            var compactPicker = Control<ComboBox>("CompactFolderPicker");
            Assert(compactPicker.Visibility == Visibility.Visible && compactPicker.Items.Count == session.Folders.Count + 3 && ((FolderInfo)compactPicker.Items[^1]).Name == "Корзина" &&
                ((FolderInfo)compactPicker.Items[0]).Name == "Authenticator (OTP)" &&
                ((FolderInfo)compactPicker.SelectedItem).Id == childId, "The compact folder picker does not list all folders");
            compactPicker.SelectedIndex = 1; // Zero is the section of one-time codes.
            Assert(Control<ListBox>("ItemList").Items.Count == 2, "Choosing all folders in the compact picker did not show every item");
            compactPicker.SelectedItem = compactPicker.Items.Cast<FolderInfo>().Single(folder => folder.Id == childId);
            Assert(Control<ListBox>("ItemList").Items.Cast<VaultItem>().Single().Id == textItem.Id,
                "The compact folder picker did not filter the list");
            Control<ListBox>("ItemList").SelectedIndex = 0;
            Assert(Control<Grid>("EditorPane").Visibility == Visibility.Visible &&
                Control<TextBox>("TitleField").Text == "Домашняя сеть.txt", "Selecting an item in the compact list did not open it");
            compactPicker.SelectedIndex = 1; // Zero is the section of one-time codes.
            Call("SetCompact", false);
            Capture("wide-again");
            Assert(window.Width == 1180 && window.MinWidth == 950 && Control<Border>("FoldersPane").ActualWidth == 220 &&
                Control<Border>("ListPane").ActualWidth == 310,
                "Returning to the wide view did not restore the three areas");

            // The view is chosen in "Language and appearance", in both windows. Unsaved edits and the open item stay.
            {
                bool Narrow() => (bool)Get("compact")!;
                void Marked(bool narrow, string what) { OpenLook(); Assert(Narrow() == narrow && ((System.Windows.Controls.Primitives.ToggleButton)Look("look-view0")).IsChecked == narrow && ((System.Windows.Controls.Primitives.ToggleButton)Look("look-view1")).IsChecked != narrow, what); Call("CloseLook"); }
                void ToView(bool narrow) { PickLook(narrow ? "look-view0" : "look-view1"); Assert(Narrow() == narrow, "The view did not change at once"); }
                Assert(window.FindName("ViewSwitch") is null && window.FindName("ExpandButton") is null, "The header still switches the view");
                Marked(false, "The wide view is not marked"); PickLook("look-view1"); Marked(false, "The present view chosen again changed it");
                Control<ListBox>("ItemList").SelectedIndex = 0; string openId = ((VaultItem)Get("draft")!).Id, textBefore = Control<TextBox>("TextField").Text;
                Control<TextBox>("TextField").Text = textBefore + "\nправка";
                Capture("view-wide");
                ToView(true); Marked(true, "The choice did not switch to the compact view"); Capture("view-compact");
                Assert(window.Width == 460 && ((VaultItem)Get("draft")!).Id == openId && Control<TextBox>("TextField").Text == textBefore + "\nправка" && Control<Button>("SaveButton").IsEnabled && Control<Button>("ChangesStrip").Visibility == Visibility.Visible, "Switching the view lost the open item or an edit");
                // The whole menu fits into the smallest compact window; its button is still there.
                CaptureMenu("menu-compact"); var mainMenu = Control<ContextMenu>("MainMenu");
                Assert(mainMenu.ActualWidth <= WindowLayout.MinCompactWidth && mainMenu.ActualHeight <= WindowLayout.MinHeight - 56 && Control<Button>("MenuButton") is { Visibility: Visibility.Visible, IsTabStop: true, Focusable: true }, $"The menu does not fit: {mainMenu.ActualWidth} × {mainMenu.ActualHeight}");
                // The choice after a restart: written to the settings file and read back.
                Assert(WindowLayoutStore.Load((string)Get("layoutPath")!).Compact, "The view was not written");
                Call("SetCompact", false);
                Call("RestoreWindowLayout"); view.UpdateLayout(); Marked(true, "The chosen view is not read after a restart");
                ToView(false); Assert(Control<TextBox>("TextField").Text == textBefore + "\nправка", "Switching back lost an edit");
                Control<TextBox>("TextField").Text = textBefore; Assert(!Control<Button>("SaveButton").IsEnabled, "The edit did not go away"); Capture("wide-again");
            }

            // Copy buttons of the list rows: entries only, no change of selection.
            var rows = Control<ListBox>("ItemList");
            VaultItem Row(ItemKind kind) => rows.Items.Cast<VaultItem>().Single(item => item.Kind == kind);
            // Rows have no buttons, whether selected, under the mouse or not: copying is in the editor and in quick search.
            void AssertPlainRows(string where)
            {
                view.UpdateLayout();
                foreach (var kind in new[] { ItemKind.Login, ItemKind.Text })
                {
                    var container = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromItem(Row(kind));
                    // Every button of the template counts, a hidden one too: it would appear under the mouse.
                    Assert(!Descendants<System.Windows.Controls.Primitives.ButtonBase>(container).Any(), $"A row of the list has a button: {kind}, {where}");
                }
            }
            rows.SelectedItem = Row(ItemKind.Text);
            Assert(Row(ItemKind.Login) is { Password: "", HasPassword: true }, "List rows keep passwords in memory or forget that one exists");
            AssertPlainRows("text file selected");
            rows.SelectedItem = Row(ItemKind.Login);
            AssertPlainRows("entry selected");
            Call("SetCompact", true); Call("BackToListClick", null, new RoutedEventArgs()); Capture("compact-rows");
            AssertPlainRows("compact window");
            Call("SetCompact", false); Capture("row-copy");
            rows.SelectedItem = Row(ItemKind.Login);
            copied = null; Click(copyPassword); Assert(copied == "Fictional-UI-secret" && status.Text == "Пароль скопирован", "The editor no longer copies the password");
            Click(copyLogin); Assert(copied == "demo@example.com" && status.Text == "Логин скопирован", "The editor no longer copies the username");
            Capture("row-copy");

            // Sorting is a view setting: it reorders the lists and leaves the vault and the save state alone.
            byte[] beforeSort = File.ReadAllBytes(session.FilePath);
            string Titles() => string.Join("|", rows.Items.Cast<VaultItem>().Select(item => item.Title));
            Assert(Titles() == "Домашняя сеть.txt|Почта Example" && Control<System.Windows.Controls.Primitives.ToggleButton>("SortByName").IsChecked == true,
                "Items are not sorted by title by default");
            Call("SetItemSort", ItemSort.ModifiedNewest);
            Assert(Titles() == "Домашняя сеть.txt|Почта Example" && Control<System.Windows.Controls.Primitives.ToggleButton>("SortByDate").IsChecked == true &&
                ((VaultItem)rows.SelectedItem).Kind == ItemKind.Login, "Sorting by date, newest first, failed or lost the selection");
            string FolderOrder() => string.Join("|", ((TreeViewItem)tree.Items[0]).Items.Cast<TreeViewItem>().Select(node => ((FolderInfo)node.Tag).DisplayName));
            Assert(FolderOrder() == "Заметки|Личное|Работа" && (string)Control<Button>("FolderSortButton").Content == "А→Я",
                "Folders are not sorted by name by default");
            Call("FolderSortClick", null, new RoutedEventArgs());
            Assert(FolderOrder() == "Работа|Личное|Заметки" && (string)Control<Button>("FolderSortButton").Content == "Я→А" &&
                ((FolderInfo)((TreeViewItem)tree.Items[0]).Tag).Id == session.Folders[0].Id &&
                ((TreeViewItem)tree.Items[0]).Items.Cast<TreeViewItem>().Single(node => ((FolderInfo)node.Tag).Id == parentId).Items.Count == 1,
                "Reversing the folder order failed or broke the tree");
            var chosen = (WindowLayout)Get("layout")!;
            Assert(chosen.DefaultItemSort == ItemSort.NameAscending && chosen.FolderSort == FolderSort.NameDescending,
                "The order of the folders is not kept with the window layout, or the button changed the setting");
            Assert(!Control<Button>("SaveButton").IsEnabled && beforeSort.SequenceEqual(File.ReadAllBytes(session.FilePath)),
                "Sorting marked the vault as changed or wrote to it");
            Capture("sorted");
            Call("FolderSortClick", null, new RoutedEventArgs());
            Call("SetItemSort", ItemSort.NameAscending);

            // The quick search with its button and Ctrl+K is gone: the search above the list does the work.
            Assert(new[] { "QuickSearchButton", "PaletteOverlay" }.All(name => window.FindName(name) is null), "The quick search is still there");
            rows.SelectedItem = Row(ItemKind.Login);

            // The search above the list looks through every folder; the open item shows its folder path as buttons;
            // Enter and the arrow button walk over the matches in the text, then over the found items.
            var mainSearch = Control<TextBox>("Search");
            var mainList = Control<ListBox>("ItemList");
            var matchCount = Control<TextBlock>("SearchCount");
            var nextMatch = Control<Button>("NextMatchButton");
            int FoundRows() => mainList.Items.OfType<VaultItem>().Count();
            void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            string DraftId() => ((VaultItem)Get("draft")!).Id;
            string rootId = session.Folders[0].Id;
            Call("SelectFolder", rootId);
            Assert(mainList.Items.Count == 0 && nextMatch.Visibility == Visibility.Collapsed, "The vault root lists items of nested folders");
            mainSearch.Text = "E";
            Assert(FoundRows() == 2 && mainList.Items.Count == 3 && mainList.Items[0].ToString()!.Contains("Найдено · 2") &&
                nextMatch.Visibility == Visibility.Visible && (string)nextMatch.ToolTip == "Следующее совпадение (Enter)" &&
                (string)Get("folderId")! == rootId, "Search did not look through every folder");
            // Folders with found items stand out in the tree, the others fade; the folder chosen before the search is not
            // selected meanwhile. A closed folder above a found one is opened for the search and closed again after it.
            {
                var folders = Control<TreeView>("FolderList");
                TreeViewItem Node(string id) => ((Dictionary<string, TreeViewItem>)Get("folderNodes")!)[id];
                object? Header(string id, string property) => Node(id).Header.GetType().GetProperty(property)!.GetValue(Node(id).Header);
                Border TreeRow(string id) => Descendants<Border>(Node(id)).First(border => border.Name == "Row");
                string loginFolder = session.Items.Single(item => item.Kind == ItemKind.Login).FolderId;
                var yellow = Color.FromRgb(0xFF, 0xE6, 0x8F);
                mainSearch.Clear();
                Node(parentId).IsExpanded = false;
                mainSearch.Text = "Домашняя сеть";
                Assert(FoundRows() == 1 && Node(parentId).IsExpanded && folders.SelectedItem is null,
                    "The folder of a found item is hidden inside a closed one, or another folder still looks selected");
                Capture("search-found-folder");
                Assert(!(bool)Header(childId, "IsDimmed")! && (string)Header(childId, "Count")! == "1" && ((SolidColorBrush)TreeRow(childId).Background).Color != yellow && TreeRow(childId).Opacity == 1, "The folder of the found file has no number or is yellow before the file is open");
                mainList.SelectedItem = mainList.Items.OfType<VaultItem>().Single(); Capture("search-found-folder");
                Assert((bool)Header(childId, "IsOpen")! && ((SolidColorBrush)TreeRow(childId).Background).Color == yellow, "The folder of the open file is not yellow");
                foreach (string id in ((Dictionary<string, TreeViewItem>)Get("folderNodes")!).Keys.Where(id => id != childId))
                    Assert((bool)Header(id, "IsDimmed")! && (string)Header(id, "Count")! == "" && (TreeRow(id).Opacity < 1 || ThemeAudit.On) && ((SolidColorBrush)TreeRow(id).Background).Color != yellow,
                        "A folder without found items is highlighted");
                // The other alphabet: the same file, its folder and the yellow marks in the text.
                const string alphabets = "alphabets", otherLayout = "keyboard";
                var layoutHint = Control<TextBlock>("SearchLayoutHint");
                void Toggle(string setting) => Choose(setting);
                WindowLayout Stored() => WindowLayoutStore.Load(Path.Combine(root, WindowLayout.FileName));
                mainSearch.Text = "domashnyaya";
                Assert(CurrentLayout() is { SearchBothAlphabets: false, SearchOtherLayout: false } && mainList.Items.Count == 0, "The search settings are on without being chosen");
                Toggle(alphabets);
                Assert(Stored() is { SearchBothAlphabets: true, SearchOtherLayout: false },
                    "The setting for both alphabets was not stored");
                Assert(FoundRows() == 1 && !(bool)Header(childId, "IsDimmed")!, "Latin letters did not find a Cyrillic title");
                mainSearch.Text = "router";
                mainList.SelectedItem = mainList.Items.OfType<VaultItem>().Single();
                Settle(); Capture("search-other-alphabet"); Settle();
                Assert(matchCount.Text == "1 / 2" && (int)Get("markupView")!.GetType().GetProperty("HitAreas", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Get("markupView"))! == 2,
                    "Both spellings of a word are not marked in the text: " + matchCount.Text);
                Toggle(alphabets);
                Assert(!Stored().SearchBothAlphabets && matchCount.Text == "1 / 1", "Switching the setting off did not change the open search");
                // A forgotten keyboard layout: "ljvfiyzz" is "домашняя" on the same keys.
                mainSearch.Text = "ljvfiyzz";
                Assert(mainList.Items.Count == 0 && layoutHint.Visibility == Visibility.Collapsed, "The layout is corrected without its setting");
                Toggle(otherLayout);
                Assert(FoundRows() == 1 && !(bool)Header(childId, "IsDimmed")! && layoutHint.Visibility == Visibility.Visible &&
                    layoutHint.Text == "По запросу «ljvfiyzz» ничего нет. Показано для «домашняя»." && Stored().SearchOtherLayout,
                    "The other keyboard layout did not find the file or was not explained: " + layoutHint.Text);
                Capture("search-other-layout");
                mainSearch.Text = "Example";
                Assert(layoutHint.Visibility == Visibility.Collapsed && FoundRows() == 2, "A query with results was corrected");
                Toggle(otherLayout);
                Assert(!Stored().SearchOtherLayout, "The layout setting was not switched off");
                mainSearch.Text = "Почта Example";
                Assert(!(bool)Header(loginFolder, "IsDimmed")! && (loginFolder == childId || (bool)Header(childId, "IsDimmed")!),
                    "The highlight did not follow the new query");
                mainSearch.Clear();
                Assert(!Node(parentId).IsExpanded && ReferenceEquals(folders.SelectedItem, Node(rootId)) && !(bool)Header(childId, "IsDimmed")! && (string)Header(rootId, "Count")! == "0",
                    "The tree did not return to its state before the search");
                Capture("search-cleared-folders");
                Assert(TreeRow(rootId).Opacity == 1 && ((SolidColorBrush)TreeRow(rootId).Background).Color != yellow, "The highlight stayed after the search");
                // A click on the highlighted folder leaves the search and keeps the way to that folder open.
                mainSearch.Text = "Домашняя сеть";
                Node(childId).IsSelected = true;
                Assert(mainSearch.Text.Length == 0 && (string)Get("folderId")! == childId && Node(parentId).IsExpanded &&
                    Node(childId).IsSelected && FoundRows() == 1, "A highlighted folder did not open");
                // The same with the folder that was already chosen before the search.
                mainSearch.Text = "Домашняя сеть";
                Node(childId).IsSelected = true;
                Assert(mainSearch.Text.Length == 0 && (string)Get("folderId")! == childId, "The folder chosen before the search did not open");
                Call("SelectFolder", rootId);
                mainSearch.Text = "E";
                Assert(FoundRows() == 2, "The search did not start again");
            }
            Key(mainSearch, "SearchKeyDown", System.Windows.Input.Key.Enter);
            Assert(Get("draft") is VaultItem && mainList.SelectedIndex == 1, "Enter in the search did not open the first found item");
            mainList.SelectedItem = mainList.Items.OfType<VaultItem>().Single(item => item.Id == textItem.Id);
            Settle();
            Assert(DraftId() == textItem.Id && matchCount.Text == "1 / 6", "The open file did not count the matches in its text");
            var markup = Get("markupView")!;
            int MarkedAreas() => (int)markup.GetType().GetProperty("HitAreas", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(markup)!;
            Rect? CurrentMark() => (Rect?)markup.GetType().GetProperty("CurrentHit", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(markup);
            Capture("search-all-folders"); Settle();
            Assert(MarkedAreas() == 5 && CurrentMark() is { Width: > 0 }, "The matches were not marked in the text: " + MarkedAreas());
            var firstMark = CurrentMark()!.Value;
            Click(nextMatch);
            Settle();
            Assert(matchCount.Text == "2 / 6" && DraftId() == textItem.Id && CurrentMark() is { } secondMark && secondMark != firstMark,
                "The arrow button did not go to the next match");
            Capture("search-all-folders");
            for (int step = 0; step < 3; step++) Call("StepMatch", 1);
            Assert(matchCount.Text == "5 / 6" && DraftId() == textItem.Id, "The last match of the text was skipped");
            Call("StepMatch", 1);
            Assert(DraftId() != textItem.Id && mainList.SelectedItem is VaultItem { Kind: ItemKind.Login },
                "After the last match the next found item was not opened");
            var rowConverter = (System.Windows.Data.IValueConverter)window.Resources["ItemTitleConverter"];
            object foundFile = mainList.Items.OfType<VaultItem>().Single(item => item.Id == textItem.Id);
            Assert(((string)rowConverter.Convert(foundFile, typeof(string), "sub", System.Globalization.CultureInfo.InvariantCulture)).EndsWith(" › Synthetic child") &&
                (Visibility)rowConverter.Convert(foundFile, typeof(Visibility), "pathIcon", System.Globalization.CultureInfo.InvariantCulture) == Visibility.Visible,
                "Found rows do not show their folder");
            Assert(((TextQuery)rowConverter.Convert(foundFile, typeof(TextQuery), "query", System.Globalization.CultureInfo.InvariantCulture)).Text == "E",
                "Found rows do not get the query to mark in their titles");
            mainList.SelectedItem = mainList.Items.OfType<VaultItem>().Single(item => item.Id == textItem.Id);
            Assert(((FolderInfo)Control<ComboBox>("ItemFolder").SelectedItem).Name.EndsWith(" / Synthetic child") && ((string)Control<ComboBox>("ItemFolder").ToolTip).EndsWith(" / Synthetic child"),
                "The open item does not show its whole folder path");
            mainSearch.Clear();
            Assert(DraftId() == textItem.Id && nextMatch.Visibility == Visibility.Collapsed && matchCount.Text.Length == 0, "Clearing the search closed the item or left the match counter");
            Settle();
            Assert(MarkedAreas() == 0, "Marks stayed in the text after the search was cleared");
            mainSearch.Text = "E";
            Call("SelectFolder", childId);
            Assert(mainSearch.Text.Length == 0 && (string)Get("folderId")! == childId && FoundRows() == 1,
                "Choosing a folder did not leave the search");
            // A match far down a long text is brought to the middle of the visible part of the editor.
            mainList.SelectedIndex = 0;
            var longBox = Control<TextBox>("TextField");
            var longScroll = Control<ScrollViewer>("EditorScroll");
            longBox.Text = string.Join('\n', Enumerable.Range(1, 200).Select(number => number == 150 ? "строка с меткой zzz" : "вымышленная строка " + number));
            Capture("search-long-text");
            mainSearch.Text = "zzz";
            Settle(); Capture("search-long-text"); Settle();
            double markY = longBox.TranslatePoint(new Point(0, CurrentMark()!.Value.Top + CurrentMark()!.Value.Height / 2), longScroll).Y;
            Assert(matchCount.Text == "1 / 1" && longScroll.VerticalOffset > 0 && Math.Abs(markY - longScroll.ViewportHeight / 2) < 4,
                $"The match was not brought to the middle of the editor: {markY} of {longScroll.ViewportHeight}");
            mainSearch.Clear();
            Call("RevertClick", null, new RoutedEventArgs());
            mainSearch.Text = "nothing like this";
            Key(mainSearch, "SearchKeyDown", System.Windows.Input.Key.Enter);
            Key(mainSearch, "SearchKeyDown", System.Windows.Input.Key.Escape);
            Assert(mainSearch.Text.Length == 0, "Esc did not clear the search");
            Assert(!Control<Button>("SaveButton").IsEnabled, "Quick search changed the vault");
            Await((Task)Call("LockVault")!);
            using (var reopened = VaultSession.Open(vaultPath, password))
            {
                Assert(reopened.Items.Count == 2, "UI saves not readable after reopen");
                Assert(reopened.GetItem(textItem.Id).FolderId == childId, "Moved file did not keep its destination");
                Assert(reopened.Folders.Any(folder => folder.ParentId == parentId && folder.DisplayName == "Synthetic child"),
                    "Nested folder did not survive reopening");
                Set("session", reopened); Call("EnterWorkspace");
                var list = Control<ListBox>("ItemList");
                Assert(list.Items.Count == 2, "Reopening did not show both entries and files");
                Await((Task)Call("LockVault")!);
            }
            Assert(Control<PasswordBox>("PasswordField").Password.Length == 0, "Password field not cleared on lock");
            Assert(Control<Button>("GeneratePasswordButton").Visibility == Visibility.Collapsed &&
                Control<MenuItem>("VersionsMenuItem").Visibility == Visibility.Collapsed, "Vault actions stayed on the start screen");

            // Start screen with recent files: the last one in the card, the others below.
            var recentPaths = CurrentLayout().RecentVaults.Select(item => item.Path).ToArray();
            Assert(recentPaths.Length == 3 && recentPaths[0] == Path.GetFullPath(vaultPath) && recentPaths[1] == Path.GetFullPath(textOnlyPath),
                "The recent list is not in the order of opening");
            Assert(Control<FrameworkElement>("WelcomeRecent").Visibility == Visibility.Visible &&
                Control<FrameworkElement>("WelcomeIntro").Visibility == Visibility.Collapsed &&
                Control<TextBlock>("RecentName").Text == "synthetic-ui.kdbx" && Control<Border>("RecentLatestBadge").Visibility == Visibility.Visible &&
                Control<DockPanel>("RecentPasswordRow").Visibility == Visibility.Visible &&
                (string)Control<Button>("WelcomeOpenButton").Content == "Открыть другой файл" &&
                (string)Control<Button>("WelcomeCreateButton").Content == "Создать хранилище",
                "The start screen does not show the last file with a password field");
            var others = Control<ItemsControl>("OtherRecentList").Items.Cast<object>().ToArray();
            string Prop(object row, string name) => (string)row.GetType().GetProperty(name)!.GetValue(row)!;
            Assert(others.Length == 2 && Prop(others[0], "Name") == Path.GetFileName(textOnlyPath) && Prop(others[0], "Warning") == "" &&
                Prop(others[1], "Name") == "synthetic-text-only.kdbx" && Prop(others[1], "Warning") == "есть версия новее",
                "Other recent files or the newer-version mark are wrong");
            Capture("welcome-recent");
            var cardPassword = Control<PasswordBox>("RecentPassword");
            Assert(!(bool)Await2((Task<bool>)Call("OpenRecent")!) && status.Text == "Введите главный пароль" && Get("session") is null,
                "An empty master password was accepted");
            Call("OtherRecentClick", new Button { DataContext = others[0] }, new RoutedEventArgs());
            Assert(Control<TextBlock>("RecentName").Text == Path.GetFileName(textOnlyPath) &&
                Control<Border>("RecentLatestBadge").Visibility == Visibility.Collapsed, "A click on another recent file did not make it the card");
            cardPassword.Password = password;
            Assert((bool)Await2((Task<bool>)Call("OpenRecent")!) && Get("session") is VaultSession fromCard &&
                fromCard.FilePath == Path.GetFullPath(textOnlyPath) && cardPassword.Password.Length == 0 &&
                Control<Grid>("Workspace").Visibility == Visibility.Visible, "The card did not open its file or kept the password");
            Assert(CurrentLayout().RecentVaults[0].Path == Path.GetFullPath(textOnlyPath), "Opening from the card did not move the file to the top");
            Await((Task)Call("LockVault")!);

            // A file that is gone: grey, "file not found", no password field, can be removed from the list.
            string missing = Path.Combine(root, "gone_2026-01-01_v3.kdbx");
            Set("layout", CurrentLayout() with { RecentVaults = CurrentLayout().RecentVaults.Touch(missing, DateTime.UtcNow) });
            Call("UpdateWelcome");
            Assert(Control<TextBlock>("RecentInfo").Text.Contains("файл не найден") &&
                Control<DockPanel>("RecentPasswordRow").Visibility == Visibility.Collapsed &&
                Control<Button>("RecentRemoveButton").Visibility == Visibility.Visible, "A missing file is not shown as missing");
            Capture("welcome-missing");
            Click(Control<Button>("RecentRemoveButton"));
            Assert(!CurrentLayout().RecentVaults.Contains(missing) && Control<TextBlock>("RecentName").Text == Path.GetFileName(textOnlyPath),
                "Removing a missing file from the list failed");
            string settings = File.ReadAllText(Path.Combine(root, WindowLayout.FileName));
            Assert(settings.Contains("synthetic-ui.kdbx", StringComparison.Ordinal) && !settings.Contains(missing.Replace("\\", "\\\\"), StringComparison.Ordinal) &&
                !settings.Contains(password, StringComparison.Ordinal) && !settings.Contains("Fictional-UI-secret", StringComparison.Ordinal) &&
                !settings.Contains("Почта Example", StringComparison.Ordinal) && !settings.Contains("demo@example.com", StringComparison.Ordinal),
                "The settings file holds more than paths and times");
            Assert(Control<ListBox>("ItemList").Items.Count == 0, "Items not cleared on lock");

            // Attachments: list and drop zone on the frame, preview decoded from memory, add/remove edit the draft.
            string attachDir = Path.Combine(root, "attachment-sources");
            Directory.CreateDirectory(attachDir);
            string pngPath = Path.Combine(attachDir, "Фото счётчика (пример).png");
            var greenPixels = Enumerable.Range(0, 4 * 3).SelectMany(_ => new byte[] { 0x59, 0x70, 0x2F, 0xFF }).ToArray();
            var pngEncoder = new PngBitmapEncoder();
            pngEncoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(4, 3, 96, 96, PixelFormats.Bgra32, null, greenPixels, 16)));
            using (var pngFile = File.Create(pngPath)) pngEncoder.Save(pngFile);
            string pdfPath = Path.Combine(attachDir, "Договор (пример).pdf");
            File.WriteAllBytes(pdfPath, System.Security.Cryptography.RandomNumberGenerator.GetBytes(2048));
            string attachVault = Path.Combine(root, "synthetic-attachments.kdbx");
            using (var attachSession = VaultSession.Create(attachVault, password))
            {
                Set("session", attachSession); Call("EnterWorkspace");
                Call("Add", ItemKind.Login);
                Control<TextBox>("TitleField").Text = "Договор аренды (пример)";
                var attachmentList = Control<ItemsControl>("AttachmentList");
                Assert(Control<TextBlock>("AttachmentsTitle").Text == "Вложения · 0" &&
                    Control<Border>("AttachmentListBorder").Visibility == Visibility.Collapsed &&
                    Control<Grid>("AttachmentDropZone").Visibility == Visibility.Visible, "An item without attachments shows a list");
                Assert((bool)Await2((Task<bool>)Call("AddAttachmentFiles", (IReadOnlyList<string>)[pngPath, pdfPath, pdfPath])!),
                    "Files were not added");
                var attachmentRows = attachmentList.Items.Cast<object>().ToArray();
                Assert(attachmentRows.Select(row => Prop(row, "Name")).SequenceEqual(["Договор (пример) (2).pdf", "Договор (пример).pdf", "Фото счётчика (пример).png"]),
                    "Attachment names or the ' (2)' suffix are wrong: " + string.Join(", ", attachmentRows.Select(row => Prop(row, "Name"))));
                Assert(attachmentRows.Select(row => Prop(row, "Badge")).SequenceEqual(["PDF", "PDF", "PNG"]) &&
                    Prop(attachmentRows[2], "Info").StartsWith("Картинка · 1 КБ · добавлено ") && Prop(attachmentRows[0], "Info").StartsWith("Документ · 2 КБ"),
                    "Badges or the type, size and date line are wrong: " + Prop(attachmentRows[2], "Info"));
                Assert(attachmentRows.Select(row => (Visibility)row.GetType().GetProperty("PreviewVisibility")!.GetValue(row)!)
                    .SequenceEqual([Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible]), "Preview is offered for a non-image");
                Assert(Control<TextBlock>("AttachmentsTitle").Text == "Вложения · 3" &&
                    Control<TextBlock>("AttachmentsTotal").Text == "всего 5 КБ" &&
                    Control<Button>("SaveButton").IsEnabled && Control<TextBlock>("VaultSpaceText").Text.StartsWith("≈ ") &&
                    Control<TextBlock>("VaultSpaceText").Text.EndsWith(" из 512 МБ"), "The attachment header, total or space bar is wrong: " +
                    Control<TextBlock>("AttachmentsTotal").Text + " | " + Control<TextBlock>("VaultSpaceText").Text);
                var listed = Control<ListBox>("ItemList").Items.Cast<VaultItem>().Single();
                Assert(listed.AttachmentCount == 3, "The list does not count the unsaved attachments");

                // The frame: the editor scrolled to the attachments, list attachmentRows and the dashed drop zone drawn.
                Capture("attachments-top");
                Control<ScrollViewer>("EditorScroll").ScrollToEnd();
                var attachmentsFrame = Capture("attachments");
                var dropOutline = Control<System.Windows.Shapes.Rectangle>("DropOutline");
                var dropColor = PixelAt(attachmentsFrame, dropOutline.TranslatePoint(new Point(8, dropOutline.ActualHeight / 2), view));
                Assert(dropColor == Color.FromRgb(0xF1, 0xF7, 0xF3), "The drop zone is not on the frame: " + dropColor);
                var badge = Descendants<Border>(attachmentList).First(border => border.Width == 40);
                var badgeColor = PixelAt(attachmentsFrame, badge.TranslatePoint(new Point(4, 4), view));
                Assert(badgeColor == Color.FromRgb(0xCF, 0xE3, 0xD6), "The attachment list is not on the frame: " + badgeColor);
                var clip = Descendants<StackPanel>(Control<ListBox>("ItemList")).First(panel => panel.Name == "ClipBadge");
                Assert(clip.Visibility == Visibility.Visible && clip.ActualWidth > 0 && Descendants<TextBlock>(clip).Single().Text == "3", "The list row has no paper clip with the count");

                // Preview: decoded from the protected bytes in memory, never from a file.
                Window? previewed = null;
                Set("showAttachmentWindow", (Action<Window>)(shown => previewed = shown));
                Call("PreviewAttachmentClick", new Button { DataContext = attachmentRows[2] }, new RoutedEventArgs());
                var image = (BitmapSource)previewed!.GetType().GetProperty("Image")!.GetValue(previewed)!;
                Assert(image.PixelWidth == 4 && image.PixelHeight == 3 && previewed.Title == "Фото счётчика (пример).png",
                    "The image preview did not decode the picture");
                var decoded = new byte[4];
                new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(1, 1, 1, 1), decoded, 4, 0);
                Assert(decoded.SequenceEqual(new byte[] { 0x59, 0x70, 0x2F, 0xFF }), "The previewed pixels differ from the attachment");
                previewed.Close();

                // Saving with the busy indicator, then reopening: the same bytes.
                var saving = (Task)Call("SaveChanges", new object?[] { null })!;
                Assert(Control<Grid>("BusyOverlay").Visibility == Visibility.Collapsed && Control<Grid>("SaveFilling").Visibility == Visibility.Visible && Control<Border>("SaveBlocker").Visibility == Visibility.Visible,
                    "Saving is not shown on the button, or something covers the window");
                Await(saving);
                Assert(Control<Grid>("BusyOverlay").Visibility == Visibility.Collapsed && !Control<Button>("SaveButton").IsEnabled,
                    "The busy indicator stayed or the save did not finish");
                Assert(Control<TextBlock>("SaveState").Text.StartsWith("Последнее сохранение: ") &&
                    Control<TextBlock>("SaveState").Text.EndsWith(" КБ"), "The header does not show the vault size: " + Control<TextBlock>("SaveState").Text);
                string savedId = listed.Id;
                using (var check = VaultSession.Open(attachVault, password))
                {
                    var stored = check.GetItem(savedId).Attachments.Single(a => a.Name == "Фото счётчика (пример).png");
                    Assert(stored.Content.ReadBytes().SequenceEqual(File.ReadAllBytes(pngPath)), "The saved attachment differs from the file");
                }

                // Remove asks first; it makes the draft edited, and Revert brings the attachment back.
                string? asked = null;
                bool answer = false;
                Set("confirm", (Func<string, string, string, bool>)((title, message, accept) => { asked = message + " / " + accept; return answer; }));
                attachmentRows = attachmentList.Items.Cast<object>().ToArray();
                Call("RemoveAttachmentClick", new Button { DataContext = attachmentRows[0] }, new RoutedEventArgs());
                Assert(asked == "Удалить вложение «Договор (пример) (2).pdf»? / Удалить" && attachmentList.Items.Count == 3 &&
                    !Control<Button>("SaveButton").IsEnabled, "Removing did not ask or removed without consent");
                answer = true;
                Call("RemoveAttachmentClick", new Button { DataContext = attachmentRows[0] }, new RoutedEventArgs());
                Assert(attachmentList.Items.Count == 2 && Control<Button>("SaveButton").IsEnabled &&
                    (bool)Prop2("Dirty") &&
                    Control<TextBlock>("SaveState").Text.StartsWith("Не сохранено правок: 1"), "Removing did not mark the vault unsaved");
                Call("RevertClick", null, new RoutedEventArgs());
                Assert(attachmentList.Items.Count == 3 && !Control<Button>("SaveButton").IsEnabled, "Revert did not bring the attachment back");

                // Above 100 MB of vault the user is warned first ("Add" / "Cancel"). A sparse file: nothing is read when cancelled.
                string bigPath = Path.Combine(attachDir, "большой архив (пример).zip");
                using (var big = new FileStream(bigPath, FileMode.CreateNew)) big.SetLength(150L * 1024 * 1024);
                answer = false; asked = null;
                Assert(!(bool)Await2((Task<bool>)Call("AddAttachmentFiles", (IReadOnlyList<string>)[bigPath])!) &&
                    asked?.StartsWith("Хранилище станет примерно 150 МБ. Открытие и каждое сохранение") == true && asked.EndsWith(" / Добавить") &&
                    attachmentList.Items.Count == 3 && !Control<Button>("SaveButton").IsEnabled, "No warning above 100 MB: " + asked);
                File.Delete(bigPath);
                Await((Task)Call("LockVault")!);
            }

            // JSON and plain text: attachment previews from memory, and "Text / JSON" of a ".json" text file.
            object Member(object target, string name) =>
                target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target)!;
            void PumpUntil(Func<bool> done, string message)
            {
                for (var limit = DateTime.UtcNow.AddSeconds(60); !done() && DateTime.UtcNow < limit;)
                {
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    Thread.Sleep(10);
                }
                Assert(done(), message);
            }
            string goodJson = Path.Combine(attachDir, "настройки (пример).json");
            File.WriteAllText(goodJson, "{\"сервер\":\"example.com\",\"порты\":[80,443],\"tls\":null}");
            string badJson = Path.Combine(attachDir, "битый (пример).json");
            File.WriteAllText(badJson, "{\n\"a\": 1,\n\"b\": oops\n}");
            string jsonVault = Path.Combine(root, "synthetic-json.kdbx");
            using (var jsonSession = VaultSession.Create(jsonVault, password))
            {
                Set("session", jsonSession); Call("EnterWorkspace");
                Call("Add", ItemKind.Text);
                Assert(Control<Border>("TextViewSwitch").Visibility == Visibility.Collapsed, "A text file without .json offers the JSON view");
                Control<TextBox>("TitleField").Text = "data.json";
                const string storedJson = "{\"x\":{\"y\":[1,2]},\"z\":\"# не заголовок\"}";
                Control<TextBox>("TextField").Text = storedJson;
                Assert(Control<Border>("TextViewSwitch").Visibility == Visibility.Visible, "A .json text file has no Text / JSON switch");
                Assert((bool)Await2((Task<bool>)Call("AddAttachmentFiles", (IReadOnlyList<string>)[goodJson, badJson])!), "JSON files were not added");
                var jsonRows = Control<ItemsControl>("AttachmentList").Items.Cast<object>().ToArray();
                Assert(jsonRows.All(row => (Visibility)Member(row, "PreviewVisibility") == Visibility.Visible), "JSON attachments have no View button");
                Window? shownText = null;
                Set("showAttachmentWindow", (Action<Window>)(w => shownText = w));
                Call("PreviewAttachmentClick", new Button { DataContext = jsonRows.Single(row => Prop(row, "Name") == "настройки (пример).json") }, new RoutedEventArgs());
                PumpUntil(() => shownText is not null, "The JSON preview did not open");
                var textView = Member(shownText!, "View");
                var body = (TextBox)Member(textView, "Body");
                Assert(body.IsReadOnly && body.FontFamily.Source.StartsWith("Consolas") &&
                    body.Text.Replace("\r\n", "\n") == "{\n  \"сервер\": \"example.com\",\n  \"порты\": [\n    80,\n    443\n  ],\n  \"tls\": null\n}" &&
                    ((TextBlock)Member(textView, "Warning")).Visibility == Visibility.Collapsed, "The JSON attachment is not shown formatted: " + body.Text);
                ((TextBox)Member(textView, "Query")).Text = "TLS";
                Assert((bool)textView.GetType().GetMethod("FindNext", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(textView, null)! &&
                    body.SelectedText == "tls", "Search inside the preview did not find the text");
                copied = null;
                Click(LogicalDescendants<Button>(shownText!).Single(button => (string)button.Content == "Копировать всё"));
                Assert(copied == body.Text && status.Text == "Текст скопирован", "Copy all did not copy the shown text");
                shownText!.Close(); shownText = null;
                Call("PreviewAttachmentClick", new Button { DataContext = jsonRows.Single(row => Prop(row, "Name") == "битый (пример).json") }, new RoutedEventArgs());
                PumpUntil(() => shownText is not null, "The broken JSON preview did not open");
                textView = Member(shownText!, "View");
                var badWarning = (TextBlock)Member(textView, "Warning");
                Assert(((TextBox)Member(textView, "Body")).Text == File.ReadAllText(badJson) && badWarning.Visibility == Visibility.Visible &&
                    badWarning.Text == "Файл не является корректным JSON, показан исходный текст (ошибка в строке 3).",
                    "Broken JSON is not shown as is with a warning: " + badWarning.Text);
                shownText!.Close();
                var draftNow = (VaultItem)Get("draft")!;
                Assert(draftNow.Attachments.Single(a => a.Name == "настройки (пример).json").Content.ReadBytes().SequenceEqual(File.ReadAllBytes(goodJson)),
                    "Viewing changed the attachment bytes");
                Await((Task)Call("SaveChanges", new object?[] { null })!);

                // The JSON view of the file's own text: formatted, read-only, the text and the saved state unchanged.
                Call("JsonViewClick", null, new RoutedEventArgs());
                var jsonView = Control<FrameworkElement>("JsonView");
                var jsonBody = (TextBox)Member(jsonView, "Body");
                Assert(jsonView.Visibility == Visibility.Visible && Control<Grid>("TextHost").Visibility == Visibility.Collapsed &&
                    Control<StackPanel>("TextTools").Visibility == Visibility.Collapsed && jsonBody.IsReadOnly &&
                    jsonBody.Text.Replace("\r\n", "\n") == "{\n  \"x\": {\n    \"y\": [\n      1,\n      2\n    ]\n  },\n  \"z\": \"# не заголовок\"\n}",
                    "The JSON view is not shown formatted: " + jsonBody.Text);
                Assert(Control<TextBox>("TextField").Text == storedJson && ((VaultItem)Get("draft")!).Text == storedJson &&
                    !Control<Button>("SaveButton").IsEnabled && !(bool)Prop2("Dirty") &&
                    Control<TextBlock>("SaveState").Text.StartsWith("Последнее сохранение: "), "The JSON view changed the text or made the vault unsaved");
                Control<ScrollViewer>("EditorScroll").ScrollToHome();
                Capture("json-view");
                Call("PlainViewClick", null, new RoutedEventArgs());
                Assert(Control<Grid>("TextHost").Visibility == Visibility.Visible && jsonView.Visibility == Visibility.Collapsed, "Back to Text failed");
                Call("JsonViewClick", null, new RoutedEventArgs());
                Call("ShowDraft");
                Assert(Control<Grid>("TextHost").Visibility == Visibility.Visible, "A file did not open in the Text view");
                using (var check = VaultSession.Open(jsonVault, password))
                    Assert(check.Items.Single().Text == storedJson, "The JSON view reformatted the stored text");
                Await((Task)Call("LockVault")!);
            }

            // The two lines above an open item: the title is its own input field, the folder and the buttons for the text are under it.
            using (var headerSession = VaultSession.Create(Path.Combine(root, "synthetic-header.kdbx"), password))
            {
                string NewItemId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                string home = headerSession.Folders[1].Id;
                headerSession.AddFolder("Договоры и ключи", home);
                string nested = headerSession.Folders.Single(folder => folder.DisplayName == "Договоры и ключи").Id;
                const string longFile = "Домашняя сеть, роутеры и договоры с провайдером за 2026 год.txt", longEntry = "Токен Test API для сервера сборки и резервного копирования";
                const string body = "# Домашняя сеть\nИмя сети: Example Home\nРоутер: demo-router, вход admin-demo\n---\n# Ключи и договоры\nСертификат для vpn.example.org";
                VaultItem File1(string title, string folder) => new(NewItemId(), folder, ItemKind.Text, title, Text: body);
                VaultItem Entry1(string title, string folder) => new(NewItemId(), folder, ItemKind.Login, title, "test-bot", "Fictional-secret-761!", "https://api.example.com");
                var samples = new (string Name, VaultItem Item)[] { ("file", File1("Домашняя сеть.txt", home)), ("file-long", File1(longFile, nested)), ("file-json", File1("настройки.json", nested)),
                    ("entry", Entry1("Токен Test API", home)), ("entry-long", Entry1(longEntry, nested)) };
                headerSession.SaveItems(samples.Select(sample => sample.Item).ToArray());
                Set("session", headerSession); Call("EnterWorkspace");
                var titleBox = Control<TextBox>("TitleField"); var folderBox = Control<ComboBox>("ItemFolder");
                Assert(new[] { "EditorTitle", "KindCaption", "FolderCrumbs" }.All(name => window.FindName(name) is null), "The old lines above the item are still there");
                double Y(FrameworkElement element) => element.TranslatePoint(new Point(), Control<ScrollViewer>("EditorScroll")).Y;
                double X2(FrameworkElement element) => element.TranslatePoint(new Point(element.ActualWidth, 0), Control<Grid>("EditorPane")).X;
                foreach (bool narrow in new[] { false, true })
                {
                    Call("SetCompact", narrow);
                    foreach (int index in new[] { 0, 1, 5, 6, 3, 7 }) // Russian, English, Arabic and the languages with the longest names of the buttons.
                    {
                        SetLanguage(index);
                        foreach (var (name, item) in samples)
                        {
                            Call("ShowItem", item.Id);
                            string where = $"{name}, {(narrow ? "compact" : "wide")}, language {index}";
                            Capture($"header-{name}-{(narrow ? "compact" : "wide")}{(index == 0 ? "" : "-" + index)}");
                            bool file = item.Kind == ItemKind.Text;
                            var first = file ? (item.Title.EndsWith(".json") ? Control<Grid>("TextHost") : Control<Grid>("TextHost")) : (FrameworkElement)Control<StackPanel>("LoginFields");
                            Assert(Control<StackPanel>("EditorHeader").ActualHeight <= 76, "The header takes more than two lines: " + where);
                            Assert(Y(first) <= (narrow ? 97 : 103), $"The content starts at {Y(first)}: {where}");
                            var toolBox = Control<StackPanel>("TextToolsBox");
                            Assert(Control<Button>("ExpiryButton").Visibility == (item.Title.EndsWith(".json") ? Visibility.Collapsed : Visibility.Visible), "The date button: " + where);
                            Assert(X2(toolBox) <= Control<Grid>("EditorPane").ActualWidth - 15 && folderBox.ActualWidth >= 60 &&
                                (!file || folderBox.TranslatePoint(new Point(folderBox.ActualWidth, 0), view).X <= toolBox.TranslatePoint(new Point(), view).X), "The second line does not fit: " + where);
                            if (!item.Title.EndsWith(".json")) Assert(Control<TextBlock>("ExpiryLabel").Text.Length > 1 && (narrow || Control<System.Windows.Documents.Run>("HeadingLabel").Text.Length > 1), "The buttons lost names that fit: " + where);
                            Assert(ReferenceEquals(toolBox.Parent, Control<Border>(file ? "FileToolsHost" : "NoteToolsHost")), "The buttons for the text are in the wrong line: " + where);
                            if (file) Assert(Y(Control<TextBlock>("AttachmentsTitle")) + 20 <= Control<ScrollViewer>("EditorScroll").ActualHeight, "The title of the attachments is not visible: " + where);
                            Assert(((string)titleBox.ToolTip).StartsWith(item.Title) && ((string)folderBox.ToolTip).EndsWith(((FolderInfo)folderBox.SelectedItem).DisplayName) && !Control<Button>("SaveButton").IsEnabled, "The whole title or folder is not in the tooltip, or opening made an edit: " + where);
                        }
                    }
                    SetLanguage(0);
                }
                var headerBack = Control<Button>("BackButton");
                Assert((string)headerBack.Content == "←" && (string)headerBack.ToolTip == "Назад к списку" && System.Windows.Automation.AutomationProperties.GetName(headerBack) == "Назад к списку" && headerBack.Visibility == Visibility.Visible, "The compact back button is not explained");
                Call("SetCompact", false);
                Assert(headerBack.Visibility == Visibility.Collapsed && System.Windows.Automation.AutomationProperties.GetName(titleBox) == "Название" && System.Windows.Automation.AutomationProperties.GetName(folderBox) == "Папка", "The names for a screen reader are lost");
                Call("ShowItem", samples[1].Item.Id); view.UpdateLayout();
                var shownTitle = (TextBlock)titleBox.Template.FindName("Shown", titleBox);
                Assert(shownTitle.Text == longFile && shownTitle.TextTrimming == TextTrimming.CharacterEllipsis && ((FolderInfo)folderBox.SelectedItem).Name.Contains(" / Договоры и ключи"), "A long title is not shortened, or the path of a nested folder is not shown");
                // Typing in the title renames; the folder box moves the item. Both are ordinary edits that can be taken back.
                titleBox.Text = "Новое имя.txt";
                folderBox.SelectedItem = folderBox.Items.Cast<FolderInfo>().Single(folder => folder.Id == home);
                Assert(Get("draft") is VaultItem { Title: "Новое имя.txt" } renamedItem && renamedItem.FolderId == home && Control<TextBlock>("SaveState").Text.StartsWith("Не сохранено правок: 1"), "The title or the folder does not edit the item");
                Call("RevertClick", null, new RoutedEventArgs());
                Assert(titleBox.Text == longFile && ((FolderInfo)folderBox.SelectedItem).Id == nested && !Control<Button>("SaveButton").IsEnabled, "The title and the folder were not taken back");
                Call("Add", ItemKind.Login); Capture("header-new");
                Assert(titleBox.Text == "" && ((TextBlock)titleBox.Template.FindName("Hint", titleBox)) is { Text: "Название", Visibility: Visibility.Visible }, "A new item has no hint in its title");
                Call("SelectFolder", home);
                Await((Task)Call("LockVault")!);
            }

            // Expiry dates of entries and of single lines. "Today" is 27.12.2026, all names are invented.
            string expiryVault = Path.Combine(root, "synthetic-expiry.kdbx");
            using (var expirySession = VaultSession.Create(expiryVault, password))
            {
                var day = new DateOnly(2026, 12, 27);
                Set("todayNow", (Func<DateOnly>)(() => day));
                string NewDateId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                string home = expirySession.Folders[1].Id;
                // The vault keeps line breaks as "\n".
                const string netText = "# Домашняя сеть\nИмя сети: Example Home\nРоутер: demo-router, вход admin-demo\nПароль гостевой сети: Guest-demo-41 [до 02.01.2027]\n---\n# Ключи и договоры [до 05.01.2027]\n" +
                    "Ключ Test API для сервера example.com: demo-key-7Qx2 [до 20.12.2026]\nДоговор с провайдером Sample Telecom № 000-111, тариф «Домашний», оплата до 5 числа каждого месяца [до 01.04.2027]\nСертификат для vpn.example.org\nЗапасной ключ: demo-spare-19 [до 45.13.2027]";
                VaultItem Login2(string title, DateOnly? date, string note = "") => new(NewDateId(), home, ItemKind.Login, title, "demo-user", "Fictional-secret-761!", "https://example.com", note) { Expires = date };
                var net = new VaultItem(NewDateId(), home, ItemKind.Text, "Домашняя сеть.txt", Text: netText);
                var json = new VaultItem(NewDateId(), home, ItemKind.Text, "настройки.json", Text: "{\"срок\": 1} [до 02.01.2027]");
                var api = Login2("Токен Test API", day.AddDays(6)); var host = Login2("Хостинг Sample", day.AddDays(-7)); var repo = Login2("Репозиторий Demo", day.AddDays(95));
                var mailItem = Login2("Почта Example", null); var bankItem = Login2("Банк Demo", day.AddDays(19), "Карта demo [до 27.12.2026]");
                expirySession.SaveItems([net, json, api, host, repo, mailItem, bankItem]);
                Set("session", expirySession); Call("EnterWorkspace");
                var dateField = Control<TextBox>("ExpiryField"); var titleMarks = Control<StackPanel>("TitleMarks"); var textBox = Control<TextBox>("TextField");
                var saveLine = Control<TextBlock>("SaveState"); var dateList = Control<ListBox>("ItemList");
                VaultItem Draft() => (VaultItem)Get("draft")!;
                bool Clean() => !Control<Button>("SaveButton").IsEnabled && saveLine.Text.StartsWith("Последнее сохранение: ");
                string Marks() => string.Join(" + ", titleMarks.Children.Cast<FrameworkElement>().Select(mark => ((TextBlock)((Border)mark).Child).Text));
                string Chosen(string panel) => string.Join("|", Control<WrapPanel>(panel).Children.Cast<Button>().Where(button => button.FontWeight == FontWeights.SemiBold).Select(button => (string)button.Content));
                Button Quick(string panel, string name) => Control<WrapPanel>(panel).Children.Cast<Button>().Single(button => (string)button.Content == name);
                (string Text, string Tone) Badge(VaultItem item)
                {
                    view.UpdateLayout();
                    var badge = Descendants<Border>(dateList.ItemContainerGenerator.ContainerFromItem(dateList.Items.Cast<VaultItem>().Single(row => row.Id == item.Id))).Single(border => border.Name == "ExpiryBadge");
                    return badge.Visibility != Visibility.Visible ? ("", "") : (((TextBlock)badge.Child).Text, ((SolidColorBrush)badge.Background).Color.ToString());
                }
                string[] Labels()
                {
                    CallMarkup("Update"); var shown = (System.Collections.IEnumerable)Get("markupView")!.GetType().GetProperty("Labels", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Get("markupView"))!;
                    return shown.Cast<object>().Select(label => (string)label.GetType().GetField("Item1")!.GetValue(label)!).ToArray();
                }
                void CallMarkup(string method, params object[] args) => Get("markupView")!.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Get("markupView"), args);

                // No date by default: a new entry, an entry saved without one, and just looking at things change nothing.
                Capture("expiry-list");
                foreach (var item in new[] { mailItem, api, host, repo, bankItem, net, json }) { Call("ShowItem", item.Id); Capture("expiry-item"); Assert(Clean() && Draft() == expirySession.GetItem(item.Id), "Opening made an edit: " + item.Title); }
                Call("ShowItem", mailItem.Id);
                Assert(dateField.Text == "" && Chosen("ExpiryQuick") == "Без срока" && titleMarks.Children.Count == 0 && Draft().Expires is null, "An entry without a date shows one");
                Call("Add", ItemKind.Login);
                Assert(dateField.Text == "" && Chosen("ExpiryQuick") == "Без срока" && Draft().Expires is null && Clean(), "A new entry got a date");
                Call("ExpiryCalendarClick", null, new RoutedEventArgs());
                Assert(Chosen("ExpiryWindowQuick") == "Без срока" && Control<TextBox>("ExpiryInput").Text == "" && Descendants<Button>(Control<System.Windows.Controls.Primitives.UniformGrid>("ExpiryDays")).All(button => button.Background == Brushes.Transparent), "The date window proposes a date by itself");
                Click(Control<Button>("ExpiryDone"));
                Assert(Draft().Expires is null && Clean(), "Done without a date changed the entry");

                // The list: only near and past dates, of the entry or of its text.
                Assert(Badge(api) == ("6 дней", "#FFFFF1CF") && Badge(host) == ("7 дней назад", "#FFF6DEDA") && Badge(repo).Text == "" && Badge(mailItem).Text == "" && Badge(json).Text == "" &&
                    Badge(net) == ("7 дней назад", "#FFF6DEDA") && Badge(bankItem) == ("сегодня", "#FFFFF1CF"), "The list marks other dates");

                // The entry: quick buttons, typing, the calendar, no date again; everything is an ordinary edit.
                Call("ShowItem", mailItem.Id);
                Click(Quick("ExpiryQuick", "+30 дней"));
                Assert(Draft().Expires == day.AddDays(30) && dateField.Text == "26.01.2027" && Chosen("ExpiryQuick") == "+30 дней" && Marks() == "до 26.01.2027" && saveLine.Text.StartsWith("Не сохранено правок: 1") &&
                    expirySession.GetItem(mailItem.Id).Expires is null && status.Text == "Действует до 26.01.2027. Нажмите «Сохранить», чтобы записать в файл", "+30 days: " + Marks() + " " + status.Text);
                dateField.Text = "10.1.2027";
                Assert(Draft().Expires == new DateOnly(2027, 1, 10) && Marks() == "осталось 14 дней" && Badge(mailItem).Text == "14 дней", "A typed date was not taken: " + Marks());
                dateField.Text = "45.13.2027";
                Assert(Draft().Expires == new DateOnly(2027, 1, 10) && Control<TextBlock>("ExpiryError").Visibility == Visibility.Visible, "A wrong date changed the entry or was not explained");
                Call("ExpiryFieldLeft", null, null); Assert(dateField.Text == "10.01.2027" && Control<TextBlock>("ExpiryError").Visibility == Visibility.Collapsed && status.Text.StartsWith("Такой даты нет"), "The field keeps a wrong date after leaving it");
                Call("ExpiryCalendarClick", null, new RoutedEventArgs());
                Capture("expiry-calendar");
                var days = Descendants<Button>(Control<System.Windows.Controls.Primitives.UniformGrid>("ExpiryDays")).ToArray();
                Assert(days.Length == 42 && Control<TextBlock>("ExpiryMonthName").Text == "январь 2027" && (DateOnly)days[0].Tag == new DateOnly(2026, 12, 28) && days.Single(button => button.Background != Brushes.Transparent).Tag is DateOnly { Day: 10 }, "The calendar shows another month or day");
                Click(days.Single(button => (DateOnly)button.Tag == new DateOnly(2027, 1, 31)));
                Assert(Control<TextBox>("ExpiryInput").Text == "31.01.2027" && Draft().Expires == new DateOnly(2027, 1, 10), "Choosing a day did not wait for Done");
                Click(Control<Button>("ExpiryCancel")); Assert(Draft().Expires == new DateOnly(2027, 1, 10), "Cancel changed the date");
                Click(Quick("ExpiryQuick", "Без срока"));
                Assert(Draft().Expires is null && Clean() && titleMarks.Children.Count == 0 && dateField.Text == "", "No date did not bring the entry back");
                Click(Quick("ExpiryQuick", "+1 год")); Await((Task)Call("SaveChanges", new object?[] { null })!);
                Assert(Draft().Expires == new DateOnly(2027, 12, 27) && Clean(), "The date was not saved");
                using (var check = VaultSession.Open(expiryVault, password)) Assert(check.GetItem(mailItem.Id).Expires == new DateOnly(2027, 12, 27), "The saved date differs");
                Call("ShowItem", api.Id); Capture("expiry-entry"); Assert(Marks() == "осталось 6 дней", "Yellow mark: " + Marks());
                Call("ShowItem", host.Id); Assert(Marks() == "закончился 7 дней назад", "Red mark: " + Marks());
                Call("ShowItem", bankItem.Id); Capture("expiry-entry-note"); Assert(Marks() == "до 15.01.2027" && Labels().SequenceEqual(["заканчивается сегодня"]), "An entry with a date in its note: " + Marks());

                // Lines of a file.
                Call("ShowItem", net.Id); Capture("expiry-file");
                Assert(Labels().SequenceEqual(["осталось 6 дней", "осталось 9 дней", "7 дней назад", "до 01.04.2027"]) && Marks() == "" && textBox.Text == netText, "Labels: " + string.Join("|", Labels()) + "; " + Marks());
                var converter2 = (System.Windows.Data.IValueConverter)window.Resources["ItemTitleConverter"];
                Assert((string)converter2.Convert(net, typeof(string), "sub", System.Globalization.CultureInfo.InvariantCulture)! == "Файл · сроков: 4", "The row does not count the dates");
                int LineAt(string text) => textBox.Text.IndexOf(text, StringComparison.Ordinal);

                textBox.CaretIndex = LineAt("vpn.example");
                Call("UpdateTextMenu");
                Assert((string)Control<MenuItem>("TextMenuDate").Header == "Добавить срок действия" && Control<MenuItem>("TextMenuDate").IsEnabled && Control<MenuItem>("TextMenuNoDate").Visibility == Visibility.Collapsed, "The text menu does not offer a date");
                Click(Control<Button>("ExpiryButton"));
                Assert(Control<Canvas>("ExpiryOverlay").Visibility == Visibility.Visible && Chosen("ExpiryWindowQuick") == "Без срока" && Control<TextBox>("ExpiryInput").Text == "" && Control<TextBlock>("ExpiryQuote").Text == "Сертификат для vpn.example.org", "A line without a date opens with a date chosen");
                Click(Control<Button>("ExpiryDone")); Assert(textBox.Text == netText && Clean(), "Done without a date changed the text");
                Click(Control<Button>("ExpiryButton")); Click(Quick("ExpiryWindowQuick", "+7 дней")); Capture("expiry-window"); Click(Control<Button>("ExpiryDone"));
                Assert(textBox.Text.Contains("Сертификат для vpn.example.org [до\u00A003.01.2027]\n") && saveLine.Text.StartsWith("Не сохранено правок: 1") && Labels().Contains("осталось 7 дней") && Marks() == "", "The date was not written into the line");
                Assert(textBox.Undo() && textBox.Text == netText && Clean(), "One undo did not take the date back");
                textBox.CaretIndex = LineAt("Пароль гостевой"); Call("UpdateTextMenu");
                Assert((string)Control<MenuItem>("TextMenuDate").Header == "Изменить срок действия" && Control<MenuItem>("TextMenuNoDate").Visibility == Visibility.Visible, "The text menu does not offer to change the date");
                Call("LineExpiryClick", null, new RoutedEventArgs()); Assert(Control<TextBox>("ExpiryInput").Text == "02.01.2027", "The date of the line is not chosen in the window");
                Click(Quick("ExpiryWindowQuick", "Без срока")); Click(Control<Button>("ExpiryDone"));
                Assert(textBox.Text.Contains("Guest-demo-41\n") && status.Text.StartsWith("Срок убран"), "No date did not remove the mark");
                textBox.Undo();
                textBox.Select(LineAt("Имя сети"), LineAt("---") - LineAt("Имя сети")); Click(Control<Button>("ExpiryButton"));
                Assert(Control<TextBlock>("ExpiryCaption").Text == "Срок действия строк: 3", "Several lines: " + Control<TextBlock>("ExpiryCaption").Text);
                Control<TextBox>("ExpiryInput").Text = "31.12.2026"; Click(Control<Button>("ExpiryDone"));
                Assert(ExpiryMarks.Parse(textBox.Text).Count(mark => mark.Date == new DateOnly(2026, 12, 31)) == 3, "The date was not given to every selected line");
                Call("RevertClick", null, new RoutedEventArgs()); Assert(textBox.Text == netText && Clean(), "Revert did not bring the text back");

                // Keys next to a mark.
                string guest = "Guest-demo-41 [до 02.01.2027]";
                textBox.CaretIndex = LineAt(guest) + guest.Length; Call("KeepMarkLast"); textBox.SelectedText = "-new"; Assert(textBox.Text.Contains("Guest-demo-41-new [до 02.01.2027]\n"), "Typed text broke the mark");
                textBox.CaretIndex = LineAt("41-new") + 6; Call("EditNearMark", System.Windows.Input.Key.Enter); Assert(textBox.Text[textBox.CaretIndex] == '\n' && textBox.Text[textBox.CaretIndex - 1] == ']', "Enter would carry the date to the next line");
                Assert((bool)Call("EditNearMark", System.Windows.Input.Key.Back)! && textBox.Text.Contains("41-new\n---") && textBox.CaretIndex == LineAt("41-new") + 6, "Backspace did not erase the whole mark");
                Assert(textBox.Undo() && textBox.Text.Contains("41-new [до 02.01.2027]"), "Undo did not bring the mark back");
                Call("RevertClick", null, new RoutedEventArgs());

                // A heading wraps the words, not the label; a line with a wrong date is plain text; a narrow window; JSON has no dates.
                Call("SetCompact", true); Capture("expiry-file-compact"); Labels(); Capture("expiry-file-compact"); Assert(Labels().Length == 4 && Marks() == "" && Control<Button>("ExpiryButton").Visibility == Visibility.Visible && Control<StackPanel>("EditorHeader").ActualHeight <= 76, "The compact file: " + string.Join("|", Labels()));
                textBox.CaretIndex = LineAt("Сертификат"); Click(Control<Button>("ExpiryButton")); Capture("expiry-window-compact");
                var windowBox = Control<Border>("ExpiryBox"); Point boxCorner = windowBox.TranslatePoint(new Point(), view), boxEnd = windowBox.TranslatePoint(new Point(windowBox.ActualWidth, windowBox.ActualHeight), view);
                Assert(boxCorner.X >= 0 && boxCorner.Y >= 0 && boxEnd.X <= 444 && boxEnd.Y <= 721, $"The date window leaves the compact window: {boxCorner} {boxEnd}"); Click(Control<Button>("ExpiryCancel"));
                Call("ShowItem", api.Id); Capture("expiry-entry-compact"); Assert(Marks() == "6 дней", "The compact mark: " + Marks());
                Call("BackToListClick", null, new RoutedEventArgs()); Capture("expiry-list-compact"); Assert(Badge(api).Text == "6 дней", "The compact list has no marks");
                Call("SetCompact", false);
                Call("ShowItem", json.Id); Call("UpdateTextMenu"); Capture("expiry-json");
                Assert(Control<Button>("ExpiryButton").Visibility == Visibility.Collapsed && Control<MenuItem>("TextMenuDate").Visibility == Visibility.Collapsed && Labels().Length == 0 && titleMarks.Children.Count == 0, "Dates are offered in a JSON file");

                // Every language has its words; the mark in the text stays the same.
                Call("ShowItem", net.Id);
                var words = new HashSet<string>();
                for (int index = 0; index < languageCount; index++) { SetLanguage(index); Capture("expiry-language-" + index); Assert(words.Add(string.Join("|", Labels())) && textBox.Text == netText && !Control<Button>("SaveButton").IsEnabled, "Labels are not translated: " + index); }
                SetLanguage(0);

                // Midnight passes while the program is open.
                Call("ShowItem", bankItem.Id); day = day.AddDays(1); Call("CheckDay");
                Assert(Badge(bankItem) == ("1 день назад", "#FFF6DEDA") && Labels().SequenceEqual(["1 день назад"]) && Badge(api).Text == "5 дней" && Clean(), "The new day is not shown: " + Badge(bankItem).Text);

                Call("ShowItem", api.Id); Call("ExpiryCalendarClick", null, new RoutedEventArgs());
                Await((Task)Call("LockVault")!);
                Assert(Control<Canvas>("ExpiryOverlay").Visibility == Visibility.Collapsed && dateField.Text == "" && titleMarks.Children.Count == 0 && !((DispatcherTimer)Get("dayTimer")!).IsEnabled, "Closing the vault left dates or their window");
                Set("todayNow", (Func<DateOnly>)(() => DateOnly.FromDateTime(DateTime.Now)));
            }

            // Every edit waits for "Save": the file stays the same byte for byte, the list under "Unsaved changes" shows what will be written.
            void ChangesPart()
            {
                string changesVault = Path.Combine(root, "synthetic-changes.kdbx");
                using var changesSession = TestVault.Create(changesVault, password, new AtomicVaultFile(busyWait: TimeSpan.FromMilliseconds(300)));
                string NewChangeId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                string FolderOf(string name) => ((IReadOnlyList<FolderInfo>)Call("CurrentFolders", changesSession)!).Single(folder => folder.DisplayName == name).Id;
                string personal = changesSession.Folders.Single(folder => folder.DisplayName == "Личное").Id, work = changesSession.Folders.Single(folder => folder.DisplayName == "Работа").Id, notes = changesSession.Folders.Single(folder => folder.DisplayName == "Заметки").Id;
                VaultItem Demo2(string title, string login, string secret, string site, string folder) => new(NewChangeId(), folder, ItemKind.Login, title, login, secret, site);
                const string netBefore = "# Домашняя сеть\nИмя сети: Example Home\nРоутер: demo-router\nВход: admin-demo\nПароль гостевой сети: Guest-demo-41\n\n# Провайдер\nSample Telecom, договор № 000-111\nТариф: «Домашний 100»\nТелефон поддержки: 000-00-00\nОплата до 5 числа каждого месяца\n\n# Разное\nЗапасной ключ роутера: demo-spare-19";
                var bank = Demo2("Банк Demo", "demo-user", "Demo-bank-55", "https://bank.example.com", personal); var mail2 = Demo2("Почта Example", "demo@example.com", "Demo-old-2025", "https://example.com", personal);
                var repo2 = Demo2("Репозиторий Demo", "dev@example.com", "Demo-repo-2026", "https://git.example.com", personal); var forum = Demo2("Старый форум", "old-demo", "Demo-forum-1", "https://forum.example.org", personal);
                var home2 = new VaultItem(NewChangeId(), notes, ItemKind.Text, "Домашняя сеть.txt", Text: netBefore) { Attachments = [new("Схема.png", AttachmentContent.FromBytes(new byte[2048]))] };
                var bankCode = new OtpCode(NewChangeId(), "Банк Demo", "demo-user", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
                changesSession.SaveItems([bank, mail2, repo2, forum, home2], [new(bankCode.Id, bankCode)]);
                Set("session", changesSession); Call("EnterWorkspace");
                byte[] onDisk = File.ReadAllBytes(changesVault);
                var countLine = Control<TextBlock>("SaveState"); var overlay3 = Control<Canvas>("ChangesOverlay"); var changeList = Control<ItemsControl>("ChangesList");
                int Count() => (int)window.GetType().GetProperty("PendingCount", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
                void Untouched(int count, string what) => Assert(Count() == count && File.ReadAllBytes(changesVault).SequenceEqual(onDisk) &&
                    (count == 0 ? countLine.Text.StartsWith("Последнее сохранение: ") && !Control<Button>("SaveButton").IsEnabled : countLine.Text.StartsWith($"Не сохранено правок: {count} · ") && Control<Button>("SaveButton").IsEnabled &&
                        VersionShown().EndsWith($"→ v.{changesSession.Version + 1}")),
                    $"{what}: {countLine.Text}, the file {(File.ReadAllBytes(changesVault).SequenceEqual(onDisk) ? "is untouched" : "HAS CHANGED")}");
                string AllText(DependencyObject parent) => string.Join("|", Descendants<TextBlock>(parent).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
                bool answer2 = false; string? question = null;
                Set("askYesNo", (Func<string, string, bool>)((message, title) => { question = message; return answer2; }));
                Assert(!Control<Button>("SaveStateButton").IsHitTestVisible && Control<TextBlock>("SaveStateArrow").Text == "", "Without edits the line under the name of the vault is a button");
                Call("OpenChanges"); Assert(overlay3.Visibility == Visibility.Collapsed, "An empty list opened");

                // Each kind of edit, one after another; each can disappear by itself.
                Call("ShowItem", bank.Id); Control<TextBox>("LoginField").Text = "demo-user-2"; Untouched(1, "A field"); Control<TextBox>("LoginField").Text = "demo-user"; Untouched(0, "A field typed back");
                Set("layout", CurrentLayout() with { BasketDays = 0 }); // Deleted for good, so there is a question. The basket has checks of its own: BasketTests.
                Call("ShowItem", forum.Id); Click(LogicalDescendants<Button>(Control<StackPanel>("EditorFields")).Single(button => button.Content as string == "Удалить элемент"));
                Assert(question == "Удалить выбранный элемент?", "Deleting does not ask"); Untouched(0, "A refused deletion"); Assert(Get("draft") is not null, "A refused deletion closed the item");
                answer2 = true; Call("DeleteItemClick", null, new RoutedEventArgs()); Untouched(1, "A deleted entry");
                Assert(Control<ListBox>("ItemList").Items.Count == 4 && Get("draft") is null && status.Text.StartsWith("Удалено: «") && status.Text.EndsWith("». Файл хранилища изменится после «Сохранить»") && changesSession.Items.Count == 5, "A deleted entry stayed in the list");
                Control<TextBox>("Search").Text = "."; Assert(Control<ListBox>("ItemList").Items.OfType<VaultItem>().Count() <= 4 && Control<ListBox>("ItemList").Items.OfType<VaultItem>().All(item => !((System.Collections.IDictionary)Get("deletedItems")!).Contains(item.Id)), "The search finds a deleted entry"); Control<TextBox>("Search").Clear();
                string rootFolder = changesSession.Folders[0].Id;
                Call("AddFolder", "Проекты", rootFolder); Untouched(2, "A new folder"); string projects = FolderOf("Проекты");
                Call("AddFolder", "Временная", projects); Untouched(3, "A new subfolder"); string temporary = FolderOf("Временная");
                Assert(((FolderInfo)((TreeViewItem)((TreeViewItem)Control<TreeView>("FolderList").Items[0]).Items.Cast<TreeViewItem>().Single(node => ((FolderInfo)node.Tag).Id == projects).Items[0]).Tag).Id == temporary, "The tree does not show a new subfolder");
                Call("SelectFolder", temporary); Call("DeleteFolderClick", null, new RoutedEventArgs()); Untouched(2, "A new folder deleted again");
                Call("RenameFolder", work, "Служба"); Untouched(3, "A renamed folder"); Call("RenameFolder", work, "Работа"); Untouched(2, "A folder renamed back");
                Call("MoveFolder", work, projects); Untouched(3, "A moved folder"); Call("MoveFolder", projects, work); Untouched(3, "A folder moved into its own subfolder"); Call("MoveFolder", work, rootFolder); Untouched(2, "A folder moved back");
                Call("MoveFolder", work, projects); Call("RenameFolder", work, "Служба"); Untouched(3, "A moved and renamed folder");
                Call("MoveItemDraft", repo2.Id, work); Untouched(4, "A moved entry");
                Call("Add", ItemKind.Login); Untouched(4, "An empty new entry"); Control<TextBox>("TitleField").Text = "Хостинг Sample"; Control<PasswordBox>("PasswordField").Password = "Demo-host-A1"; Untouched(5, "A new entry");
                Call("ShowItem", bank.Id); Control<TextBox>("LoginField").Text = "demo-user-2"; Control<TextBox>("SiteField").Text = "https://online.bank.example.com"; Control<TextBox>("ExpiryField").Text = "31.12.2099"; Untouched(6, "Three fields of one entry");
                Call("ShowItem", mail2.Id); Control<PasswordBox>("PasswordField").Password = "Demo-new-2026-xy"; Untouched(7, "A password");
                // An emptied folder can be deleted; what is in the way counts with the unsaved edits.
                Call("SelectFolder", notes); Assert(!Control<MenuItem>("FolderMenuDelete").IsEnabled, "A folder with a file can be deleted");
                Call("MoveItemDraft", home2.Id, projects); Call("SelectFolder", notes); Assert(Control<MenuItem>("FolderMenuDelete").IsEnabled, "A folder emptied by unsaved edits cannot be deleted");
                Call("DeleteFolderClick", null, new RoutedEventArgs()); Untouched(9, "A deleted folder");
                // The editor takes back the edits of the open item; its deleted folder comes back with it.
                Call("ShowItem", home2.Id); Call("RevertClick", null, new RoutedEventArgs()); Untouched(7, "An item taken back into a deleted folder");
                Assert(status.Text.Contains("Удалённая папка этого элемента тоже вернулась") && ((FolderInfo)Control<ComboBox>("ItemFolder").SelectedItem).Id == notes, "The deleted folder did not come back: " + status.Text);
                Control<TextBox>("TextField").Text = netBefore.Replace("Guest-demo-41", "Guest-demo-58").Replace("Тариф: «Домашний 100»", "Тариф: «Домашний 300»\nСкорость: 300 Мбит/с").Replace("до 5 числа", "до 10 числа").Replace("demo-spare-19", "demo-spare-20");
                string addedPath = Path.Combine(root, "договор (пример).txt"); File.WriteAllText(addedPath, "вымысел");
                Assert(Await2((Task<bool>)Call("AddAttachmentFiles", (IReadOnlyList<string>)[addedPath])!), "The attachment was not added"); Untouched(8, "A text with an attachment");
                Call("OpenOtpSection"); Set("otpMenuRow", Control<ItemsControl>("OtpList").Items[0]); Control<MenuItem>("OtpMenuDelete").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Click(Control<Button>("OtpDialogMain")); Untouched(9, "A deleted code");

                // The list: one row for one thing, only for looking.
                Call("ShowItem", mail2.Id); Capture("changes-closed");
                Assert(Control<TextBlock>("SaveStateArrow").Text == " ▾" && Control<Button>("SaveStateButton").IsHitTestVisible, "The line with the number of edits is not a button");
                Click(Control<Button>("SaveStateButton")); Capture("changes-open"); Capture("changes-open");
                Assert(overlay3.Visibility == Visibility.Visible && changeList.Items.Count == 9 && Control<TextBlock>("SaveStateArrow").Text == " ▴" && Control<TextBlock>("ChangesTitle").Text == "Попадёт в файл после сохранения: 9" &&
                    Control<TextBlock>("ChangesSummary").Text == "изменено 4, новых 2, перемещено 1, удалено 2", "The head of the list: " + Control<TextBlock>("ChangesSummary").Text);
                var scroller = Descendants<ScrollViewer>(changeList).First();
                string shownAll = "";
                for (double at = 0; ; at += 150) { scroller.ScrollToVerticalOffset(at); view.UpdateLayout(); shownAll += AllText(changeList) + "\n"; if (at >= scroller.ScrollableHeight) break; }
                foreach (string part in new[] { "demo-user → demo-user-2", "→ https://online.bank.example.com", "Без срока → 31.12.2099", "перемещена", "Личное → Проекты / Служба", "новая папка", "новая", "удалена", "Была в папке «Личное»", "Работа → Служба", "+ добавлено: договор (пример).txt", "Пароль гостевой сети: Guest-demo-58", "Скорость: 300 Мбит/с", "Показать все изменённые места: 4", "удалён" })
                    Assert(shownAll.Contains(part), "The list does not show: " + part + "\n" + shownAll);
                foreach (string secret in new[] { "Demo-old-2025", "Demo-new-2026-xy", "Demo-host-A1", "Demo-forum-1", "Demo-bank-55", "GEZD" }) Assert(!shownAll.Contains(secret), "The list gives away a password or a key: " + secret);
                Assert(!Descendants<Button>(changeList).Concat(Descendants<Button>(Control<Border>("ChangesBox"))).Any(button => AllText(button) is "Отменить" or "Вернуть" or "Отменить всё" or "Убрать"), "The list has buttons that take edits back");
                scroller.ScrollToTop(); view.UpdateLayout();
                Button RowLink(string text) { for (double at = 0; ; at += 100) { scroller.ScrollToVerticalOffset(at); view.UpdateLayout(); if (Descendants<Button>(changeList).FirstOrDefault(button => AllText(button) == text) is { } found) return found; Assert(at < scroller.ScrollableHeight, "No link in the list: " + text); } }
                Click(RowLink("Показать")); view.UpdateLayout(); Capture("changes-password");
                Assert(AllText(changeList).Contains("Demo-old-2025 → Demo-new-2026-xy"), "Show does not show the two passwords");
                Click(RowLink("Скрыть")); view.UpdateLayout(); Assert(!AllText(changeList).Contains("Demo-old-2025"), "Hide left the password");
                Click(RowLink("Показать все изменённые места: 4")); view.UpdateLayout(); Capture("changes-text"); RowLink("Свернуть");
                Assert(File.ReadAllBytes(changesVault).SequenceEqual(onDisk) && Count() == 9, "Looking at the list changed something");
                Click(RowLink("Репозиторий Demo")); Assert(overlay3.Visibility == Visibility.Collapsed && changeList.ItemsSource is null && ((VaultItem)Get("draft")!).Id == repo2.Id, "A click on a title did not open the entry");

                // The compact window: a strip under the header.
                Call("SetCompact", true); Capture("changes-compact-closed");
                var strip = Control<Button>("ChangesStrip");
                Assert(strip.Visibility == Visibility.Visible && StripShown() == "v.2 → v.3   Не сохранено правок: 9 ▾" && countLine.Text.StartsWith("Есть правки"), "The compact window has no strip with the number of edits");
                Click(strip); Capture("changes-compact"); Capture("changes-compact");
                var changesBox = Control<Border>("ChangesBox"); Point corner = changesBox.TranslatePoint(new Point(), view), end = changesBox.TranslatePoint(new Point(changesBox.ActualWidth, changesBox.ActualHeight), view);
                Assert(corner.X >= 0 && corner.Y >= strip.TranslatePoint(new Point(0, strip.ActualHeight), view).Y && end.X <= 444 && end.Y <= 721, $"The list leaves the compact window: {corner} {end}");
                Call("CloseChanges"); Call("SetCompact", false); Assert(strip.Visibility == Visibility.Collapsed && VersionShown() == "v.2 → v.3", "The strip stayed in the wide window, or the version is wrong: " + VersionShown());
                for (int index = 1; index < languageCount; index++) { SetLanguage(index); Click(Control<Button>("SaveStateButton")); Capture("changes-language-" + index); Assert(!AllText(Control<Border>("ChangesBox")).Contains("изменено") && !AllText(changeList).Contains("Логин"), "The list is not translated: " + index); Call("CloseChanges"); }
                SetLanguage(0);

                // The file is busy: nothing is written and nothing is lost. Then everything is written at once.
                errors.Clear();
                using (File.Open(changesVault, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert(!Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "A busy file was reported as saved");
                Assert(errors.Count == 0 && Control<Grid>("SaveFailureOverlay").Visibility == Visibility.Visible && Control<TextBlock>("FailureReason").Text == "Файл занят другой программой.", "The failed save was not reported"); Untouched(9, "After a failed save");
                Assert(changesSession.Version == 2 && VersionShown() == "v.2 → v.3", "A failed save changed the version");
                Click(Control<Button>("SaveStateButton"));
                Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && errors.Count == 0, "The edits were not saved: " + string.Join(" ", errors));
                Assert(Count() == 0 && changesSession.Version == 3 && VersionShown() == "v.3" && overlay3.Visibility == Visibility.Collapsed && status.Text == "Сохранено и проверено: v.3" && countLine.Text.StartsWith("Последнее сохранение: ") && !File.ReadAllBytes(changesVault).SequenceEqual(onDisk), "After saving: " + status.Text);
                using (var check = VaultSession.Open(changesVault, password))
                {
                    Assert(check.Folders.Select(folder => folder.Name).Order(StringComparer.Ordinal).SequenceEqual(new[] { "Корень хранилища", "Личное", "Заметки", "Проекты", "Проекты / Служба" }.Order(StringComparer.Ordinal)), "Saved folders: " + string.Join("|", check.Folders.Select(folder => folder.Name)));
                    Assert(check.Items.Count == 5 && check.Codes.Count == 0 && check.Items.All(item => item.Title != "Старый форум") && check.GetItem(repo2.Id).FolderId == work && check.GetItem(mail2.Id).Password == "Demo-new-2026-xy" &&
                        check.GetItem(bank.Id) is { Login: "demo-user-2", Site: "https://online.bank.example.com" } savedBank && savedBank.Expires == new DateOnly(2099, 12, 31) && check.GetItem(home2.Id).Attachments.Count == 2, "Some edits did not reach the file");
                }

                // Many edits and very long texts do not hold the window.
                var heap = Enumerable.Range(1, 400).Select(n => Demo2($"Сервис {n:000} Example", $"demo{n}@example.com", "Demo-old", "", personal)).ToArray();
                string longText = string.Join('\n', Enumerable.Range(0, 30_000).Select(n => "вымышленная строка " + n)); var huge = new VaultItem(NewChangeId(), personal, ItemKind.Text, "Очень длинный.txt", Text: longText);
                changesSession.SaveItems([.. heap, huge]); Call("RefreshLists");
                var pendingMap = (System.Collections.IDictionary)Get("pendingItems")!;
                foreach (var item in heap) pendingMap[item.Id] = (item with { Login = "new-" + item.Login }, (VaultItem?)item);
                pendingMap[huge.Id] = (huge with { Text = longText.Replace("строка 15000", "другая 15000") + "\nконец" }, (VaultItem?)huge);
                Call("UpdateSaveState");
                var effort = new Effort(); Call("OpenChanges"); Capture("changes-many");
                Assert(effort.Under(3000) && changeList.Items.Count == 401 && Descendants<Button>(changeList).Count() < 60, $"A long list opens in {effort} with {Descendants<Button>(changeList).Count()} buttons");
                Assert(AllText(changeList).Contains("другая 15000") && AllText(changeList).Contains("30001"), "The changed lines of a long text are not shown");
                Call("ClearPending"); Call("CloseChanges"); Call("UpdateSaveState");

                // Closing the vault forgets everything; edits that are not saved ask first (NeedsSaveDecision).
                Call("AddFolder", "Не нужна", rootFolder); Assert((bool)window.GetType().GetProperty("NeedsSaveDecision", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!, "A new folder does not count when the vault is closed");
                Call("DeleteFolder", FolderOf("Не нужна")); Call("ShowItem", bank.Id); Control<TextBox>("LoginField").Text = "x"; Call("OpenChanges"); Call("RevertClick", null, new RoutedEventArgs());
                Await((Task)Call("LockVault")!);
                Assert(overlay3.Visibility == Visibility.Collapsed && changeList.ItemsSource is null && Control<TextBlock>("ChangesTitle").Text == "" && ((System.Collections.ICollection)Get("changeOrder")!).Count == 0 && ((System.Collections.ICollection)Get("deletedItems")!).Count == 0 && ((System.Collections.ICollection)Get("pendingFolders")!).Count == 0, "Closing the vault left the list or old values");
            }

            // Saving: the filling button, the window with the steps, the window with the reason.
            void SavingPart()
            {
                string savingFolder = Path.Combine(root, "saving"), savingVault = Path.Combine(savingFolder, "demo-vault.kdbx"); Directory.CreateDirectory(savingFolder);
                string? stopAt = null; Exception? saveError = null; var gate = new ManualResetEventSlim(true);
                var savingWriter = new AtomicVaultFile(stage => { if (stage == stopAt) { if (saveError is not null) throw saveError; gate.Wait(); } }, busyWait: TimeSpan.FromSeconds(5));
                using var savingSession = TestVault.Create(savingVault, password, savingWriter);
                var fillButton = Control<Grid>("SaveFilling"); var stepsBox = Control<Border>("StepsBox"); var blocker = Control<Border>("SaveBlocker"); var failureOverlay = Control<Grid>("SaveFailureOverlay"); var saveButton = Control<Button>("SaveButton");
                string Id3() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                string folder3 = savingSession.Folders.Single(folder => folder.DisplayName == "Личное").Id;
                savingSession.SaveItems([new(Id3(), folder3, ItemKind.Login, "Почта Example", "demo@example.com", "Demo-1"), new(Id3(), folder3, ItemKind.Text, "Домашняя сеть.txt", Text: "вымысел\r\nвторая строка")]);
                Set("session", savingSession); Call("EnterWorkspace");
                int turn = 0;
                void Edit() { turn++; foreach (var item in savingSession.Items.ToArray()) { Call("ShowItem", item.Id); if (item.Kind == ItemKind.Login) Control<TextBox>("LoginField").Text = "demo-" + turn; else Control<TextBox>("TextField").Text = "вымысел\r\nправка " + turn; } }
                void Pump(Func<bool> until, string what) { var watch = System.Diagnostics.Stopwatch.StartNew(); while (!until()) { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Thread.Sleep(10); Assert(watch.ElapsedMilliseconds < 60000, "Waited in vain: " + what); } }
                string Text(DependencyObject parent) => string.Join("|", Descendants<TextBlock>(parent).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
                // Where the filling stops: it moves there for 0.3 seconds.
                double Target() => ((Rect)Control<RectangleGeometry>("SaveFillingClip").GetAnimationBaseValue(RectangleGeometry.RectProperty)).Width / saveButton.ActualWidth;
                double Filled() => Control<RectangleGeometry>("SaveFillingClip").Rect.Width / saveButton.ActualWidth;
                Task StopAt(string stage) { gate.Reset(); stopAt = stage; saveError = null; return (Task)Call("SaveChanges", new object?[] { null })!; }
                Task Continue(Task task) { stopAt = null; gate.Set(); Await(task); return task; }
                byte[] Disk() => File.ReadAllBytes(savingVault);

                // The button: its width stays, it is not full before the end, nothing covers the window, no keys get through.
                Edit(); Capture("saving-before"); double widthBefore = saveButton.ActualWidth; Assert(CurrentLayout().SaveView == SaveView.Button, "The button is not the default way");
                var running = StopAt("after-flush"); Pump(() => savingWriter is not null && Directory.GetFiles(savingFolder, "*.tmp").Length == 1, "writing");
                Assert(fillButton.Visibility == Visibility.Visible && saveButton.ActualWidth == widthBefore && stepsBox.Visibility == Visibility.Collapsed && failureOverlay.Visibility == Visibility.Collapsed && Control<Grid>("BusyOverlay").Visibility == Visibility.Collapsed && blocker.Visibility == Visibility.Visible && status.Text == "Сохраняется и проверяется", "The first step on the button");
                Capture("saving-button-1"); Assert(Filled() is > 0.1 and < 0.34, "The first step fills " + Filled());
                gate.Set(); stopAt = null; Await(running); Assert(fillButton.Visibility == Visibility.Collapsed && saveButton.Opacity == 1 && blocker.Visibility == Visibility.Collapsed && status.Text == "Сохранено и проверено: v.3" && VersionShown() == "v.3" && !saveButton.IsEnabled, "After saving: " + status.Text);
                Edit(); running = StopAt("before-replace"); Pump(() => Filled() > 0.8, "the last step"); Capture("saving-button-3"); Assert(Target() is > 0.8 and < 0.95 && Filled() < 0.95, "The last step fills " + Target());
                var keyArgs = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, keySource, 0, System.Windows.Input.Key.A) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }; window.RaiseEvent(keyArgs); Assert(keyArgs.Handled, "Keys get through while saving");
                Await(Continue(running)); Assert(status.Text == "Сохранено и проверено: v.4", "The second save: " + status.Text);
                Call("SetCompact", true); Edit(); running = StopAt("after-verify"); Pump(() => Filled() > 0.4, "the check"); Capture("saving-button-compact"); Assert(fillButton.ActualWidth == saveButton.ActualWidth, "The filling has another width in the compact window"); Await(Continue(running));

                // The window with the steps.
                Choose("save1");
                Assert(CurrentLayout().SaveView == SaveView.Steps && WindowLayoutStore.Load((string)Get("layoutPath")!).SaveView == SaveView.Steps, "The way of showing was not written at once");
                foreach (bool narrow in new[] { true, false })
                {
                    string mode = narrow ? "-compact" : ""; int from = savingSession.Version;
                    Call("SetCompact", narrow); Edit(); running = StopAt("after-flush"); Pump(() => stepsBox.Visibility == Visibility.Visible && Directory.GetFiles(savingFolder, "*.tmp").Length == 1, "the window with the steps"); Capture("saving-steps-1" + mode);
                    Assert(Text(stepsBox).Contains($"Сохранение v.{from} → v.{from + 1}") && Text(stepsBox).Contains("Правок: 2. ") && Text(stepsBox).Contains("Почта Example") && Text(stepsBox).Contains("demo-vault.kdbx") && !Text(stepsBox).Contains("Удалить прежний файл") && fillButton.Visibility == Visibility.Collapsed && Control<Button>("StepsClose").Visibility != Visibility.Visible, "The window with the steps: " + Text(stepsBox));
                    Await(Continue(running)); Capture("saving-steps-done" + mode);
                    Assert(stepsBox.Visibility == Visibility.Visible && Text(stepsBox).Contains($"Сохранено: v.{from} → v.{from + 1}") && Text(stepsBox).Split('✓').Length == 4 && blocker.Visibility == Visibility.Collapsed && status.Text == $"Сохранено и проверено: v.{from + 1}", "After saving the window shows: " + Text(stepsBox));
                    Point left = stepsBox.TranslatePoint(new Point(), view), right = stepsBox.TranslatePoint(new Point(stepsBox.ActualWidth, stepsBox.ActualHeight), view); Assert(left.X >= 0 && left.Y >= 52 && right.X <= (narrow ? 444 : 1164) && right.Y < 721, $"The window with the steps is out of place: {left} {right}");
                    Call("ShowItem", savingSession.Items[0].Id); Assert(stepsBox.Visibility == Visibility.Visible, "The window with the steps closed by itself");
                    Click(Control<Button>("StepsClose")); Assert(stepsBox.Visibility == Visibility.Collapsed && Control<StackPanel>("StepsList").Children.Count == 0, "The window with the steps does not close");
                }

                // A held file: "trying again", and it goes through by itself.
                Edit(); int waitingFrom = savingSession.Version; var holder = File.Open(savingVault, FileMode.Open, FileAccess.Read, FileShare.Read);
                running = (Task)Call("SaveChanges", new object?[] { null })!; Pump(() => status.Text == "Файл занят другой программой, пробую ещё раз", "the message about a held file"); Capture("saving-waiting"); Assert(Text(stepsBox).Contains("пробую ещё раз"), "The steps do not tell about the held file");
                holder.Dispose(); Await(running); Assert(status.Text == $"Сохранено и проверено: v.{waitingFrom + 1}", "The save did not go on: " + status.Text); Set("layout", CurrentLayout() with { SaveView = SaveView.Button });
                Edit(); holder = File.Open(savingVault, FileMode.Open, FileAccess.Read, FileShare.Read); running = (Task)Call("SaveChanges", new object?[] { null })!; Pump(() => status.Text.Contains("пробую"), "waiting on the button"); Pump(() => Filled() > 0.5, "the filling while waiting"); Capture("saving-waiting-button"); Assert(Target() is > 0.5 and < 0.95 && Filled() < 0.95 && fillButton.Visibility == Visibility.Visible, "While waiting the button is full: " + Filled());
                Await(running); Assert(failureOverlay.Visibility == Visibility.Visible && Control<TextBlock>("FailureReason").Text == "Файл занят другой программой.", "Waiting in vain is not reported"); holder.Dispose();
                Capture("failure-busy"); Click(Control<Button>("FailureRetry")); Pump(() => !(bool)Get("busy")!, "the second attempt"); Assert(failureOverlay.Visibility == Visibility.Collapsed && !saveButton.IsEnabled, "Trying again did not save");

                // Each reason; the edits, the version and the file stay.
                Edit(); byte[] stable = Disk(); int kept = savingSession.Version;
                IOException Code(int code) => new("Synthetic", unchecked((int)0x80070000) | code);
                foreach (var (error, reason) in new (Exception, string)[] { (Code(112), "На диске закончилось место."), (new UnauthorizedAccessException(), "Нет доступа: Windows не разрешает записать файл в эту папку."), (Code(21), "Папка или диск недоступны."), (Code(1392), "Причину определить не удалось."), (new InvalidOperationException(), "Причину определить не удалось.") })
                {
                    stopAt = "before-replace"; saveError = error; Assert(!Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "A failure was called a success");
                    Assert(Control<TextBlock>("FailureReason").Text == reason && Text(failureOverlay).Contains($"Файл v.{kept} цел, программа его не меняла.") && Text(failureOverlay).Contains("Ваши правки остались в окне") && Control<StackPanel>("FailureStepsBox").Visibility == Visibility.Collapsed && (string)Control<Button>("FailureDetails").Content == "Подробнее ▾" &&
                        Disk().SequenceEqual(stable) && savingSession.Version == kept && VersionShown() == $"v.{kept} → v.{kept + 1}" && saveButton.IsEnabled && blocker.Visibility == Visibility.Collapsed && status.Text == "Не сохранено. " + reason && errors.Count == 0, $"The window for {reason}: {Text(failureOverlay)}");
                }
                stopAt = null; saveError = null;
                // A damaged new file: the reason, the details, both windows.
                Action<string>? damage = stage => { if (stage == "after-flush") File.AppendAllText(Directory.GetFiles(savingFolder, "*.tmp").Single(), "x"); };
                var writerField = typeof(VaultSession).GetField("writer", BindingFlags.NonPublic | BindingFlags.Instance)!; writerField.SetValue(savingSession, new AtomicVaultFile(damage));
                foreach (bool narrow in new[] { false, true })
                {
                    Call("SetCompact", narrow); Assert(!Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "A damaged file was called saved");
                    Capture("failure" + (narrow ? "-compact" : "")); Click(Control<Button>("FailureDetails")); Capture("failure-details" + (narrow ? "-compact" : "")); Capture("failure-details" + (narrow ? "-compact" : ""));
                    Assert(Control<TextBlock>("FailureReason").Text.StartsWith("Новый файл не прошёл проверку") && Control<StackPanel>("FailureStepsBox").Visibility == Visibility.Visible && Text(failureOverlay).Contains("Проверка не прошла, новый файл удалён") && Text(failureOverlay).Contains("Подробнее ▴") && Directory.GetFiles(savingFolder).Length == 1, "The details: " + Text(failureOverlay));
                }
                Key(failureOverlay, "SaveFailureKeyDown", System.Windows.Input.Key.Escape); Assert(failureOverlay.Visibility == Visibility.Collapsed && Text(failureOverlay).Length < 200 && Disk().SequenceEqual(stable) && saveButton.IsEnabled, "Esc does not close the window, or an edit is lost");
                Call("SetCompact", false);
                for (int index = 1; index < languageCount; index++) { SetLanguage(index); Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!); Click(Control<Button>("FailureDetails")); Capture("failure-language-" + index); Assert(!Text(failureOverlay).Any(letter => letter is >= 'а' and <= 'я'), "The window is not translated: " + index + Text(failureOverlay)); Click(Control<Button>("FailureClose")); Assert(failureOverlay.Visibility == Visibility.Collapsed, "Close does not close the window"); }
                SetLanguage(0); Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!); writerField.SetValue(savingSession, savingWriter);

                // Another folder: nothing chosen, then a folder where the name is taken.
                string otherFolder = Path.Combine(root, "saving-other"); Directory.CreateDirectory(otherFolder); File.WriteAllText(Path.Combine(otherFolder, "demo-vault.kdbx"), "чужой файл");
                Set("chooseFolder", (Func<string?>)(() => null)); Click(Control<Button>("FailureFolder")); Assert(failureOverlay.Visibility == Visibility.Visible && Get("busy") is false, "Without a folder the window closed");
                Set("chooseFolder", (Func<string?>)(() => otherFolder)); Click(Control<Button>("FailureFolder")); Pump(() => !(bool)Get("busy")!, "saving into another folder");
                Assert(savingSession.FilePath == Path.Combine(otherFolder, "demo-vault (2).kdbx") && Disk().SequenceEqual(stable) && File.ReadAllText(Path.Combine(otherFolder, "demo-vault.kdbx")) == "чужой файл" && failureOverlay.Visibility == Visibility.Collapsed && Control<TextBlock>("VaultName").Text == "demo-vault (2).kdbx" && !saveButton.IsEnabled &&
                    CurrentLayout().RecentVaults[0].Path == savingSession.FilePath && CurrentLayout().RecentVaults.Contains(savingVault), "Saving into another folder: " + savingSession.FilePath);

                // The version in the name: the previous file goes away; one that is held stays and is named.
                Set("layout", CurrentLayout() with { VersionInFileName = true, SaveView = SaveView.Steps }); Edit(); string firstName = savingSession.FilePath; Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!); Capture("saving-steps-delete");
                Assert(!File.Exists(firstName) && Text(stepsBox).Contains("Удалить прежний файл|demo-vault (2).kdbx") && !status.Text.Contains("остался"), "The previous file stayed: " + status.Text);
                Edit(); string secondName = savingSession.FilePath; using (File.Open(secondName, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "A held previous file made the save fail"); Capture("saving-steps-left");
                Assert(File.Exists(secondName) && savingSession.FilePath != secondName && status.Text.EndsWith("Прежний файл не удалось удалить, он остался рядом: " + Path.GetFileName(secondName)) && Text(stepsBox).Contains("!"), "A previous file that stayed is not named: " + status.Text);
                Await((Task)Call("LockVault")!); Assert(stepsBox.Visibility == Visibility.Collapsed && Text(stepsBox).Length < 5 && Get("saveRun") is null, "Closing the vault left the titles of its items: " + Text(stepsBox)); Set("layout", CurrentLayout() with { VersionInFileName = false, SaveView = SaveView.Button });
            }

            // Past files next to the vault, and the screen for a damaged file.
            void PastFilesPart(bool inName)
            {
                string pastFolder = Path.Combine(root, "past-" + (inName ? "names" : "plain")); Directory.CreateDirectory(pastFolder); string mode = inName ? "-names" : "";
                string pastVault = Path.Combine(pastFolder, inName ? "demo-vault_2026-11-05_v1.kdbx" : "demo-vault.kdbx"); string ownFile = Path.Combine(pastFolder, "demo-vault_2020-01-01_v1.kdbx"); File.WriteAllText(ownFile, "файл пользователя");
                Set("layout", CurrentLayout() with { KeepPastFiles = true, PastFiles = 3, VersionInFileName = inName, SaveView = SaveView.Steps });
                string Files4() => string.Join(", ", Directory.GetFiles(pastFolder).Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal));
                string Text4(DependencyObject parent) => string.Join("|", Descendants<TextBlock>(parent).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
                var stepsBox4 = Control<Border>("StepsBox"); var damagedPane = Control<ScrollViewer>("DamagedPane"); string mainPath; bool answer4 = false; string? question4 = null; Set("askYesNo", (Func<string, string, bool>)((message, title) => { question4 = message; return answer4; }));
                using (var pastSession = TestVault.Create(pastVault, password))
                {
                    var entry = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), pastSession.Folders[1].Id, ItemKind.Login, "Почта Example", "demo-0"); pastSession.SaveItem(entry);
                    // Without the version in the name the window makes no past files; those of an earlier version of the program are there already.
                    if (!inName) for (int n = 1; n <= 4; n++) pastSession.SaveChanges(new() { Items = [entry with { Login = "demo-" + n }] }, new SaveOptions { PastFiles = 3 });
                    Set("session", pastSession); Call("EnterWorkspace"); Call("ShowItem", entry.Id);
                    if (!inName)
                    {
                        string was4 = Files4(); var kept4 = Directory.GetFiles(pastFolder).Where(file => file != pastVault).ToDictionary(file => file, File.ReadAllBytes);
                        Control<TextBox>("LoginField").Text = "demo-5"; Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "The save failed"); Capture("past-steps-plain");
                        Assert(Files4() == was4 && kept4.Count == 4 && kept4.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))) && pastSession.Version == 7 && !Text4(stepsBox4).Contains("оставить рядом") && !Text4(stepsBox4).Contains("Удалить") && status.Text == "Сохранено и проверено: v.7", "Without the version in the name a past file was made or deleted: " + Files4() + " " + Text4(stepsBox4));
                    }
                    else for (int n = 1; n <= 5; n++) { Control<TextBox>("LoginField").Text = "demo-" + n; Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "The save failed"); if (n == 1) { Capture("past-steps-keep" + mode); Assert(Text4(stepsBox4).Contains("Прежний файл v.2 оставить рядом") && !Text4(stepsBox4).Contains("Удалить"), "The steps with a past file: " + Text4(stepsBox4)); } }
                    if (inName) Capture("past-steps-delete" + mode); if (inName) Assert(Text4(stepsBox4).Contains("Удалить лишние предыдущие копии|Рядом останется предыдущих копий: 3") && Directory.GetFiles(pastFolder).Length == 5 && File.ReadAllText(ownFile) == "файл пользователя" && pastSession.Version == 7 && status.Text == "Сохранено и проверено: v.7", "Five saves with three past files: " + Files4() + " " + Text4(stepsBox4));
                    var window4 = (Window)Call("CreateVersionsWindow", pastSession)!; var listed4 = LogicalDescendants<TextBlock>(window4).Select(block => block.Text).ToArray(); window4.Close(); Assert(new[] { "v.7", inName ? "v.6" : "v.3", "v.5", "v.4" }.All(listed4.Contains), "The versions window misses past files: " + string.Join("|", listed4));
                    mainPath = pastSession.FilePath; Await((Task)Call("LockVault")!);
                }

                // The user opens a past version while the main file is fine: a question; "No" keeps everything, "Yes" makes it the main one.
                string pastPath = Directory.GetFiles(pastFolder, "*_v5.kdbx").Single(); byte[] pastBytes4 = File.ReadAllBytes(pastPath), mainBytes4 = File.ReadAllBytes(mainPath);
                using (var openedPast = VaultSession.Open(pastPath, password))
                {
                    Set("session", openedPast); Call("EnterWorkspace"); Call("ShowItem", openedPast.Items[0].Id); Control<TextBox>("LoginField").Text = "из прошлой"; string filesBefore4 = Files4();
                    Assert(!Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && question4!.Contains("Открыта предыдущая копия v.5, а основной файл — " + Path.GetFileName(mainPath) + " (v.7)") && Files4() == filesBefore4 && mainBytes4.SequenceEqual(File.ReadAllBytes(mainPath)) && Control<Button>("SaveButton").IsEnabled && Control<Border>("SaveBlocker").Visibility == Visibility.Collapsed && Control<Grid>("SaveFailureOverlay").Visibility == Visibility.Collapsed && !(bool)Get("busy")!, "The answer No: " + question4);
                    answer4 = true; Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && openedPast.Version == 8 && pastBytes4.SequenceEqual(File.ReadAllBytes(pastPath)) && File.ReadAllBytes(Directory.GetFiles(pastFolder, "*_v7.kdbx").Single()).SequenceEqual(mainBytes4) && Path.GetFileName(openedPast.FilePath) == (inName ? Path.GetFileName(openedPast.FilePath) : "demo-vault.kdbx") && status.Text == "Сохранено и проверено: v.8", "The answer Yes: " + Files4() + " " + status.Text);
                    question4 = null; Control<TextBox>("LoginField").Text = "ещё"; Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!); Assert(question4 is null && openedPast.Version == 9, "The question is asked again"); mainPath = openedPast.FilePath; Assert(File.Exists(Path.Combine(pastFolder, "demo-vault_v8.kdbx")) == inName, "The past file v.8: " + Files4()); Await((Task)Call("LockVault")!);
                }

                // The main file is damaged.
                string last4 = inName ? "v.8" : "v.7", older4 = inName ? "старее на 1 версию" : "старее на 2 версии";
                byte[] damagedBytes = File.ReadAllBytes(mainPath); damagedBytes[damagedBytes.Length / 2] ^= 1; File.WriteAllBytes(mainPath, damagedBytes); errors.Clear();
                Assert(!Await2((Task<bool>)Call("OpenVault", mainPath, "Wrong-fictional-password")!) && errors.Count == 1 && errors[0].Contains("неверный главный пароль либо файл повреждён") && damagedPane.Visibility == Visibility.Collapsed, "A wrong password: " + string.Join(" ", errors)); errors.Clear();
                Set("welcomePath", mainPath); Call("UpdateWelcome"); Control<PasswordBox>("RecentPassword").Password = password; Await2((Task<bool>)Call("OpenRecent")!);
                Capture("damaged" + mode); Capture("damaged" + mode); string damagedText = Text4(damagedPane);
                Assert(errors.Count == 0 && Get("session") is null && damagedPane.Visibility == Visibility.Visible && Control<Grid>("Welcome").Visibility == Visibility.Collapsed && damagedText.Contains("Файл v.9 не открывается") && damagedText.Contains("пароль верный, а файл v.9 повреждён") && damagedText.Contains("не читается") && damagedText.Contains("Открыть " + last4) && damagedText.Contains(older4) && !damagedText.Contains("Копия хран"), "The screen: " + damagedText);
                Call("SetCompact", true); Capture("damaged-compact" + mode); Capture("damaged-compact" + mode); Assert(Descendants<Button>(damagedPane).All(button => button.TranslatePoint(new Point(button.ActualWidth, 0), view).X <= 444), "The screen leaves the compact window"); Assert(Control<TextBlock>("VaultName").Text == "Хранилище не открыто", "The header over the screen: " + Control<TextBlock>("VaultName").Text); Call("SetCompact", false);
                if (!inName) { for (int index = 1; index < languageCount; index++) { SetLanguage(index); Capture("damaged-language-" + index); Assert(!Text4(damagedPane).Any(letter => letter is >= 'а' and <= 'я'), "The screen is not translated: " + index + Text4(damagedPane)); } SetLanguage(0); Capture("damaged-again"); }
                Click(Control<Button>("DamagedPassword")); Assert(damagedPane.Visibility == Visibility.Collapsed && Get("damagedVault") is null && Control<Grid>("Welcome").Visibility == Visibility.Visible && Control<TextBlock>("RecentName").Text == Path.GetFileName(mainPath) && Control<PasswordBox>("RecentPassword").Password == "", "Another password does not lead back");
                // The version is not known: nothing is made up.
                if (!inName) { var kept4 = CurrentLayout(); Set("layout", kept4 with { RecentVaults = RecentVaultList.Empty }); Await2((Task<bool>)Call("OpenVault", mainPath, password)!); Capture("damaged-unknown"); Assert(Text4(damagedPane).Contains("Файл demo-vault.kdbx не открывается") && !Text4(damagedPane).Contains("старее на"), "Without a known version: " + Text4(damagedPane)); Click(Control<Button>("DamagedPassword")); Set("layout", kept4); }
                Await2((Task<bool>)Call("OpenVault", mainPath, password)!); Capture("damaged-open"); question4 = null; Click(Descendants<Button>(damagedPane).First(button => Text4(button) == "Открыть " + last4));
                var restored = (VaultSession)Get("session")!; Assert(damagedPane.Visibility == Visibility.Collapsed && Control<Grid>("Workspace").Visibility == Visibility.Visible && restored.Version == (inName ? 8 : 7) && status.Text.StartsWith("Открыта предыдущая копия " + last4), "Opening a past version: " + status.Text);
                Call("ShowItem", restored.Items[0].Id); Control<TextBox>("LoginField").Text = "после восстановления"; Assert(VersionShown() == last4 + " → v.10", "The number after a damaged v.9: " + VersionShown()); Capture("damaged-restored" + mode);
                Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && question4 is null && restored.Version == 10 && Directory.GetFiles(pastFolder).Count(file => File.ReadAllBytes(file).SequenceEqual(damagedBytes)) == 1 && (inName || Directory.GetFiles(pastFolder, "demo-vault_damaged_????-??-??.kdbx").Length == 1 && Path.GetFileName(restored.FilePath) == "demo-vault.kdbx") && File.ReadAllText(ownFile) == "файл пользователя", "Saving after a damaged file: " + Files4());
                Await((Task)Call("LockVault")!);
            }

            // The settings as they come: a vault without a number in its name gets one with the first save. Then the name without the version again.
            void FirstNumberPart()
            {
                string folder9 = Path.Combine(root, "first-number"), vault9 = Path.Combine(folder9, "demo-vault.kdbx"), settings9 = Path.Combine(folder9, "old-settings.txt"); Directory.CreateDirectory(folder9); File.WriteAllText(settings9, "{\"Compact\":false}");
                string Files9() => string.Join(" ", Directory.GetFiles(folder9, "*.kdbx").Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal)); bool Save9(string login) { Control<TextBox>("LoginField").Text = login; return Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!); }
                using var session9 = TestVault.Create(vault9, password); var entry9 = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), session9.Folders[1].Id, ItemKind.Login, "Почта Example", "demo-0"); session9.SaveItem(entry9);
                Set("layout", WindowLayoutStore.Load(settings9) with { SaveView = SaveView.Steps, RecentVaults = RecentVaultList.Empty.Touch(vault9, DateTime.UtcNow, 2) }); Set("session", session9); Call("EnterWorkspace"); Call("ShowItem", entry9.Id); byte[] before9 = File.ReadAllBytes(vault9);
                Assert(Files9() == "demo-vault.kdbx" && Save9("demo-1") && Files9() == "demo-vault_v2.kdbx demo-vault_v3.kdbx" && File.ReadAllBytes(Path.Combine(folder9, "demo-vault_v2.kdbx")).SequenceEqual(before9) && status.Text == "Сохранено и проверено: v.3" && Control<TextBlock>("VaultName").Text == "demo-vault_v3.kdbx", "The first save: " + Files9() + " " + status.Text); Capture("first-number");
                Assert(CurrentLayout().RecentVaults.Select(recent => (Path.GetFileName(recent.Path), recent.Version)).SequenceEqual([("demo-vault_v3.kdbx", 3)]), "The recent files: " + string.Join(" ", CurrentLayout().RecentVaults.Select(recent => recent.Path)));
                foreach (string login in new[] { "demo-2", "demo-3", "demo-4" }) Assert(Save9(login), "The save failed"); string four9 = "demo-vault_v3.kdbx demo-vault_v4.kdbx demo-vault_v5.kdbx demo-vault_v6.kdbx"; Assert(Files9() == four9, "Three past files: " + Files9());
                // The name without the version, the choice of past files is still written as on: none are made, none are deleted.
                Set("layout", CurrentLayout() with { VersionInFileName = false }); Assert(CurrentLayout().KeepPastFiles && Call("get_PastFilesKept") is 0 && Save9("demo-5") && Save9("demo-6") && Files9() == four9 && session9.Version == 8 && session9.FilePath.EndsWith("_v6.kdbx"), "Without the version in the name: " + Files9());
                Set("layout", CurrentLayout() with { VersionInFileName = true }); Assert(Call("get_PastFilesKept") is 3 && Save9("demo-7") && Files9() == "demo-vault_v4.kdbx demo-vault_v5.kdbx demo-vault_v8.kdbx demo-vault_v9.kdbx", "On again: " + Files9());
                Await((Task)Call("LockVault")!);
            }

            // The label of the version: right after the name, never cut, a button; long names and three figures, both windows.
            void LabelPart()
            {
                string labelVault = Path.Combine(root, "label.kdbx"), longVault = Path.Combine(root, "Очень длинное название хранилища для проверки сокращения в шапке окна программы и ещё немного длиннее, чтобы не поместилось.kdbx");
                foreach (string labelPath in new[] { labelVault, longVault })
                using (var labelSession = TestVault.Create(labelPath, password))
                {
                    bool isLong = labelPath == longVault; string kind = isLong ? "-long" : ""; var badge4 = Control<Button>("VersionBadge"); var name4 = Control<TextBlock>("VaultName"); var strip4 = Control<Button>("ChangesStrip"); var actions = Control<StackPanel>("HeaderActions");
                    labelSession.SaveItem(new(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), labelSession.Folders[1].Id, ItemKind.Login, "Почта Example", "demo"));
                    dynamic data = typeof(VaultSession).GetField("database", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(labelSession)!;
                    if (isLong) data.CustomData.Set("easy-pass-vault:version", "998"); int number = labelSession.Version;
                    Set("session", labelSession); Call("EnterWorkspace");
                    foreach (bool narrow in new[] { false, true })
                        foreach (bool edited in new[] { false, true })
                        {
                            Call("SetCompact", narrow); Call("ShowItem", labelSession.Items[0].Id); Control<TextBox>("LoginField").Text = edited ? "demo-2" : "demo";
                            Capture($"label{(narrow ? "-compact" : "")}{(edited ? "-edited" : "")}{kind}"); Capture($"label{(narrow ? "-compact" : "")}{(edited ? "-edited" : "")}{kind}");
                            string wanted = edited ? $"v.{number} → v.{number + 1}" : $"v.{number}"; bool inStrip = narrow && edited;
                            Assert(VersionShown() == wanted && badge4.Visibility == (inStrip ? Visibility.Collapsed : Visibility.Visible) && strip4.Visibility == (inStrip ? Visibility.Visible : Visibility.Collapsed) && (!inStrip || StripShown() == wanted + "   Не сохранено правок: 1 ▾"), $"The label {wanted}, compact {narrow}: {VersionShown()} {StripShown()}");
                            if (inStrip) continue;
                            // Whole, between the name and the buttons; the name gives way.
                            double nameEnd = name4.TranslatePoint(new Point(name4.ActualWidth, 0), view).X, start = badge4.TranslatePoint(new Point(), view).X, end = badge4.TranslatePoint(new Point(badge4.ActualWidth, 0), view).X;
                            Assert(badge4.ActualWidth >= badge4.DesiredSize.Width - badge4.Margin.Left - 1 && Math.Abs(start - nameEnd - 7) < 1.5 && end <= actions.TranslatePoint(new Point(), view).X && name4.ActualWidth > 20, $"The label is out of place, compact {narrow}, edited {edited}{kind}: name to {nameEnd:0}, label {start:0}–{end:0}, buttons from {actions.TranslatePoint(new Point(), view).X:0}");
                            Assert((badge4.ReadLocalValue(System.Windows.Controls.Control.BackgroundProperty) != DependencyProperty.UnsetValue) == edited && badge4.FontSize == 11, "The colour of the label");
                        }
                    Call("SetCompact", false); Window? shown4 = null; Set("showVersionsWindow", (Func<Window, bool>)(window4 => { shown4 = window4; return false; })); Assert(((string)badge4.ToolTip).Contains("Открыть историю хранилища"), "The label does not say what it opens"); Click(badge4); Assert(Control<DockPanel>("HistoryPage").Visibility == Visibility.Visible && Control<TextBlock>("HistoryTitle").Text == "История хранилища", "The label does not open the history of the vault"); Click(badge4); Assert(Control<DockPanel>("HistoryPage").Visibility == Visibility.Collapsed && Control<Grid>("Workspace").Visibility == Visibility.Visible, "The second click does not close it");
                    Control<MenuItem>("VersionsMenuItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Assert(badge4.Focusable && badge4.IsTabStop && shown4?.Title.StartsWith("Версии хранилища") == true && LogicalDescendants<TextBlock>(shown4!).Any(block => block.Text == $"v.{number}"), "The menu does not open the versions of the vault"); shown4!.Close();
                    Control<TextBox>("LoginField").Text = "demo"; Await((Task)Call("LockVault")!); Assert(badge4.Visibility == Visibility.Collapsed, "The label stayed on the start screen");
                }
            }

            // The history: of a file and an entry, both cases of the mockup, of the whole vault, search, settings.
            void HistoryPart()
            {
                string historyVault = Path.Combine(root, "history.kdbx");
                using var historySession = TestVault.Create(historyVault, password);
                string H() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                string personal5 = historySession.Folders.Single(folder => folder.DisplayName == "Личное").Id, notes5 = historySession.Folders.Single(folder => folder.DisplayName == "Заметки").Id, work5 = historySession.Folders.Single(folder => folder.DisplayName == "Работа").Id;
                const string net8 = "# Домашняя сеть\nИмя сети: Example Home\nРоутер: demo-router\nАдрес настроек: http://192.0.2.1\nПароль гостевой сети: Guest-demo-12\nПринтер: Demo-Print, второй этаж\n\n# Провайдер\nSample Telecom, договор № 000-111\nЛичный кабинет: https://telecom.example.com\nТариф: «Домашний 100»"; string net3 = "# Домашняя сеть\nИмя сети: Example Home\nРоутер: old-router\nПароль гостевой сети: Guest-demo-12", net11 = net8.Replace("Guest-demo-12", "Guest-demo-41 [до\u00A010.01.2099]").Replace("Принтер: Demo-Print, второй этаж\n", "").Replace("100»", "300»") + "\nОплата до 5 числа каждого месяца";
                var small5 = new VaultAttachment("demo-key.txt", AttachmentContent.FromBytes(new byte[2048])); var large5 = new VaultAttachment("demo-scan.pdf", AttachmentContent.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(1_200_000)));
                var mail5 = new VaultItem(H(), personal5, ItemKind.Login, "Почта Example", "old-demo@example.com", "Demo-mail-1", "https://example.com") { Expires = new DateOnly(2099, 1, 10), Attachments = [small5, large5] }; var net5 = new VaultItem(H(), notes5, ItemKind.Text, "Домашняя сеть.txt", Text: net3); var repo5 = new VaultItem(H(), personal5, ItemKind.Login, "Репозиторий Demo", "dev@example.com", "Demo-repo-2026", "https://git.example.com"); var gone5 = new VaultItem(H(), personal5, ItemKind.Login, "Старый роутер", "admin");
                void Put(params VaultItem[] items) => historySession.SaveItems(items); void PutBack(VaultItem item, int from) => historySession.SaveChanges(new() { Items = [item], Restored = new Dictionary<string, string> { [item.Id] = "" + from } }, new SaveOptions());
                foreach (var one in new[] { mail5, repo5, net5, gone5 }) Put(one); historySession.DeleteItem(gone5.Id); Put(repo5 with { FolderId = work5 }); Put(net5 with { Text = net8 }); Put(mail5 = mail5 with { Password = "Demo-mail-2025" }); Put(mail5 with { Login = "demo@example.com", Text = "Логин сменён после переезда ящика", Attachments = [large5] }); Put(net5 with { Text = net8.Replace("demo-router", "demo-router-2") + "\nСкорость: 100 Мбит/с" }); PutBack(net5 with { Text = net11 }, 8); PutBack(mail5 with { Password = "Demo-mail-2027" }, 9);
                Set("session", historySession); Call("EnterWorkspace");
                var page5 = Control<DockPanel>("HistoryPage"); var list5 = Control<ListBox>("HistoryList"); var detail5 = Control<StackPanel>("HistoryDetail"); var button5 = Control<Button>("HistoryButton"); var note5 = Control<Border>("RestoredNote"); var search5 = Control<TextBox>("HistorySearch"); int vaultVersion = historySession.Version;
                string Words(DependencyObject parent) => string.Join("|", Descendants<TextBlock>(parent).Where(block => block.IsVisible || true).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
                string Rows5() { view.UpdateLayout(); return string.Join("\n", list5.Items.Cast<object>().Select(row => { list5.ScrollIntoView(row); view.UpdateLayout(); return Words((ListBoxItem)list5.ItemContainerGenerator.ContainerFromItem(row)); })); }
                void Pick(string name) { foreach (var row in list5.Items) { var type = row.GetType(); string own = type.GetProperty("Name")?.GetValue(row) as string ?? "v." + type.GetProperty("Number")!.GetValue(row); if (own == name) { list5.SelectedItem = row; view.UpdateLayout(); return; } } throw new Exception("No row " + name + " in " + Rows5()); }
                Button Link5(string text) { view.UpdateLayout(); return Descendants<Button>(detail5).FirstOrDefault(button => Words(button) == text) ?? throw new Exception("No button " + text + " in " + Words(detail5)); } string Tree5(string id) => string.Join(" ", historySession.GetHistory(id).Select(v => (v.IsCurrent ? "*" : "") + v.Key));
                string FileSays() => ((System.Windows.Documents.Run)window.FindName("RestoredHead")).Text + " " + ((System.Windows.Documents.Run)window.FindName("RestoredTail")).Text;

                // The button is in the second line of the header; "?" stays the last one of a file.
                Call("ShowItem", net5.Id); Capture("history-file-button"); var tools5 = Control<StackPanel>("TextTools").Children.OfType<Button>().Select(button => button.Name).ToArray(); Assert(tools5.SequenceEqual(["ExpiryButton", "HeadingButton", "DividerButton", "HistoryButton", "MarkupHelpButton"]) && Words(button5) == " История · 3" && button5.IsEnabled, "The tools of a file: " + string.Join(",", tools5) + Words(button5));
                Call("ShowItem", mail5.Id); Capture("history-entry-button"); Assert(ReferenceEquals(Control<Border>("EntryHistoryHost").Child, button5) && !Control<StackPanel>("TextTools").Children.Contains(button5) && Words(button5) == " История · 3", "The button of an entry: " + Words(button5));
                Call("Add", ItemKind.Login); Assert(!button5.IsEnabled && Words(button5).EndsWith("0"), "A new entry has a history"); Call("ShowItem", net5.Id);

                // The tree of the file and the comparison.
                Click(button5); Capture("history-file"); Capture("history-file"); string rows5 = Rows5();
                Assert(page5.Visibility == Visibility.Visible && Control<Grid>("Workspace").Visibility == Visibility.Collapsed && Control<TextBlock>("HistoryTitle").Text == "История: Домашняя сеть.txt" && Control<TextBlock>("HistoryCount").Text == "прежних версий: 3 из 10" && rows5.Split('\n').Length == 4 && rows5.Split('\n')[0].Contains("v.12") && rows5.Contains("сейчас") && rows5.Contains("от v.8") && rows5.Contains("создан файл") && rows5.Contains("изменён текст"), "The tree: " + rows5);
                string shown5 = Words(detail5); Assert(shown5.Contains("Сравнить с текущей") && shown5.Contains("Что было в v.11") && shown5.Contains("Файл переключится на v.11") && shown5.Contains("Роутер: demo-router-2") && shown5.Contains("Скорость: 100 Мбит/с") && shown5.Contains("Имя сети: Example Home"), "The comparison: " + shown5);
                Pick("v.4"); Click(Link5("Что было в v.4")); Capture("history-file-was"); Assert(Descendants<TextBox>(detail5).Single().Text == net3 && Descendants<TextBox>(detail5).Single().IsReadOnly, "What was in v.4"); Click(Link5("Сравнить с текущей"));

                // Case 1: switching without changes.
                byte[] before5 = File.ReadAllBytes(historyVault); Click(Link5("Восстановить")); Capture("history-returned"); Assert(page5.Visibility == Visibility.Collapsed && Control<TextBox>("TextField").Text == net3 && note5.Visibility == Visibility.Visible && FileSays().Contains("Возвращён текст из v.4. Нажмите «Сохранить»: файл переключится на v.4, новой версии не будет.") && status.Text == "Прежний текст возвращён, но ещё не сохранён" && File.ReadAllBytes(historyVault).SequenceEqual(before5), "Returning a version: " + FileSays());
                Click(button5); rows5 = Rows5(); Capture("history-will-switch"); Assert(rows5.Contains("станет текущей") && rows5.Contains("в файле") && !rows5.Contains("Не сохранено"), "The tree before switching: " + rows5); Click(Control<Button>("HistoryBack"));
                Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && Tree5(net5.Id) == "8 11 12 *4" && historySession.Version == vaultVersion + 1 && note5.Visibility == Visibility.Collapsed && historySession.GetItem(net5.Id).Text == net3, "Case 1: " + Tree5(net5.Id));
                Click(button5); rows5 = Rows5(); Capture("history-switched"); Assert(rows5.Split('\n')[3].Contains("v.4") && rows5.Split('\n')[3].Contains("сейчас"), "The tree after switching: " + rows5);

                // Case 2: a returned version that was changed is a branch; the last saved one takes an unsaved edit away.
                Pick("v.8"); Click(Link5("Восстановить")); Control<TextBox>("TextField").Text += "\r\nправка"; Assert(FileSays().Contains($"Текст из v.8 изменён. Нажмите «Сохранить»: появится новая версия v.{vaultVersion + 2}, она пойдёт веткой от v.8."), "A changed version: " + FileSays()); Capture("history-returned-edited");
                Click(button5); rows5 = Rows5(); Capture("history-draft"); Assert(rows5.StartsWith("Не сохранено") || rows5.Split('\n')[0].Contains("Не сохранено") && rows5.Contains($"станет v.{vaultVersion + 2}, продолжит v.8"), "The unsaved edit in the tree: " + rows5);
                Pick("v.4"); Assert(Words(detail5).Contains("Несохранённая правка исчезнет"), "The last saved version: " + Words(detail5)); Click(Link5("Восстановить")); Assert(Control<TextBox>("TextField").Text == net3 && !Control<Button>("SaveButton").IsEnabled && note5.Visibility == Visibility.Collapsed && status.Text == "Правка убрана. В полях то же, что в файле хранилища", "Taking the edit away: " + status.Text);
                Click(button5); Pick("v.8"); Click(Link5("Восстановить")); Control<TextBox>("TextField").Text += "\r\nправка"; Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && Tree5(net5.Id) == $"4 8 11 12 *{vaultVersion + 2}" && historySession.GetHistory(net5.Id)[^1].ParentKey == "8", "Case 2: " + Tree5(net5.Id));
                Click(button5); Capture("history-branch"); rows5 = Rows5(); Assert(rows5.Split('\n')[0].Contains("от v.8"), "The branch: " + rows5); Key(page5, "HistoryKeyDown", System.Windows.Input.Key.Escape); Assert(page5.Visibility == Visibility.Collapsed && detail5.Children.Count == 0 && ((System.Collections.ICollection)Get("versions")!).Count == 0, "Esc does not close the history or leaves the versions");

                // An entry: fields, passwords as dots, one field back, attachments.
                Call("ShowItem", mail5.Id); Click(button5); Pick("v.10"); Capture("history-entry"); shown5 = Words(detail5); Assert(shown5.Contains("demo@example.com → old-demo@example.com") && shown5.Contains("●●●●●●●●●● → ●●●●●●●●●●") && !shown5.Contains("Demo-mail") && shown5.Contains("пусто → demo-key.txt") && shown5.Contains("demo-scan.pdf") && shown5.Contains("в истории не хранится") && shown5.Contains("Запись переключится на v.10"), "The comparison of an entry: " + shown5);
                Click(Link5("Показать")); Assert(Words(detail5).Contains("Demo-mail-2025 → Demo-mail-2027"), "The passwords: " + Words(detail5)); Pick("v.9"); Pick("v.10"); Assert(!Words(detail5).Contains("Demo-mail"), "The passwords stay open for another version");
                Click(Link5("Что было в v.10")); Capture("history-entry-was"); shown5 = Words(detail5); Assert(shown5.Contains("Логин сменён после переезда ящика") && shown5.Contains("Личное") && !shown5.Contains("Demo-mail"), "What was in the entry: " + shown5); copied = null; Click(Descendants<Button>(detail5).First(button => button.ToolTip as string == "Скопировать пароль")); Assert(copied == "Demo-mail-2025", "The former password was not copied"); Click(Link5("Сравнить с текущей"));
                Click(Descendants<Button>(detail5).First(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Вернуть: Логин")); Assert(((VaultItem)Get("draft")!).Login == "demo@example.com" && ((VaultItem)Get("draft")!).Password == "Demo-mail-2027" && page5.Visibility == Visibility.Visible && note5.Visibility == Visibility.Collapsed && status.Text.StartsWith("Логин: возвращено значение из v.10"), "One field back: " + status.Text);
                Pick("v.10"); Click(Link5("Восстановить")); Assert(((VaultItem)Get("draft")!).Attachments.Select(file => file.Name).SequenceEqual(["demo-scan.pdf"]) && FileSays().Contains("Возвращены значения из v.10"), "A returned entry: " + FileSays()); Capture("history-entry-returned"); Assert(Control<TextBlock>("WasLogin").Text == "Сейчас в файле хранилища: old-demo@example.com" && Control<TextBlock>("WasPassword").Text == "Сейчас в файле хранилища: ●●●●●●●●●●" && Control<TextBlock>("WasSite").Visibility == Visibility.Collapsed && Control<TextBlock>("WasNote").Text.EndsWith("пусто"), "The marks of the changed fields: " + Control<TextBlock>("WasLogin").Text); Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && Tree5(mail5.Id) == "2 9 13 *10", "Switching an entry: " + Tree5(mail5.Id));

                // The history of the vault.
                Click(Control<Button>("VersionBadge")); Capture("history-vault"); Capture("history-vault"); rows5 = Rows5(); string[] vaultRows = rows5.Split('\n');
                Assert(vaultRows[0].Contains($"v.{historySession.Version}") && vaultRows[0].Contains("переключена на v.10") && rows5.Contains("удалена запись") && rows5.Contains("перенос в папку «Работа»") && rows5.Contains("переключён на v.4") && vaultRows.Length == historySession.Version - 1, "The rows of the vault: " + rows5);
                shown5 = Words(detail5); Assert(shown5.Contains("была|v.13|") || shown5.Contains("была") && shown5.Contains("стала") && shown5.Contains("Вернули старую версию. Новая не создана.") && shown5.Contains("old-demo@example.com → demo@example.com") && !shown5.Contains("Demo-mail"), "The switch: " + shown5);
                Pick("v.6"); Assert(Words(detail5).Contains("Удалено вместе с историей") && !Descendants<Button>(detail5).Any(), "A deleted entry can be opened: " + Words(detail5)); Capture("history-vault-deleted");
                search5.Text = "old-"; Capture("history-search"); rows5 = Rows5(); Assert(rows5.Contains("old-demo@example.com") && rows5.Contains("old-router") && Control<TextBlock>("HistoryCount").Text.StartsWith("найдено: ") && Words(detail5).Contains("Найдено"), "The search: " + rows5);
                foreach (string secret in new[] { "Demo-mail-2025", "Demo-repo" }) { search5.Text = secret; Assert(list5.Items.Count == 0 && Words(detail5) == "Ничего не найдено", "The search looks at passwords: " + Rows5()); } search5.Text = "Старый"; Assert(list5.Items.Count == 2, "A deleted title is not found"); search5.Text = "";
                Pick("v.8"); Click(Link5("Восстановить")); Assert(page5.Visibility == Visibility.Collapsed && ((VaultItem)Get("draft")!).Id == net5.Id && note5.Visibility == Visibility.Visible, "Restoring from the history of the vault"); Click(Control<Button>("VersionBadge")); Assert(Control<TextBlock>("HistoryNotice").Text == "Ещё не сохранено: Домашняя сеть.txt", "The notice about unsaved edits"); Pick("v.2"); Click(Link5("Открыть")); Assert(((VaultItem)Get("draft")!).Id == mail5.Id, "Open does not open the entry"); Call("ShowItem", net5.Id); Call("RevertClick", null, new RoutedEventArgs());

                // The compact window and every language.
                Call("SetCompact", true); Call("ShowItem", net5.Id); Capture("history-file-button-compact"); Click(button5); Capture("history-file-compact"); Capture("history-file-compact"); Click(Control<Button>("HistoryBack")); Call("ShowItem", mail5.Id); Click(button5); Capture("history-entry-compact"); Click(Control<Button>("HistoryBack")); Click(Control<Button>("VersionBadge")); Capture("history-vault-compact"); Capture("history-vault-compact"); Click(Control<Button>("HistoryBack")); Call("SetCompact", false);
                for (int index = 1; index < languageCount; index++) { SetLanguage(index); Call("ShowItem", mail5.Id); Click(button5); Capture("history-language-" + index); string all5 = Words(page5).Replace("Почта Example", "").Replace("Личное", "").Replace("Логин сменён после переезда ящика", ""); Assert(!all5.Any(letter => letter is >= 'а' and <= 'я'), "Not translated: " + index + " " + all5); Click(Control<Button>("HistoryBack")); Click(Control<Button>("VersionBadge")); Capture("history-vault-language-" + index); Click(Control<Button>("HistoryBack")); } SetLanguage(0);

                // The settings; many versions and long texts do not hold the window; closing the vault forgets everything.
                string big5 = string.Join('\n', Enumerable.Range(0, 30_000).Select(n => "вымышленная строка " + n)); var huge5 = new VaultItem(H(), notes5, ItemKind.Text, "Длинный.txt", Text: big5); Put(huge5); for (int n = 1; n <= 10; n++) Put(huge5 with { Text = big5.Replace("строка " + n * 1000 + "\n", "другая\n") }); Call("RefreshLists"); Call("ShowItem", huge5.Id); var effort5 = new Effort(); Click(button5); Capture("history-long"); bool quick5 = effort5.Under(4000); string opened5 = effort5.ToString(); effort5.Restart(); Click(Control<Button>("HistoryBack")); Click(Control<Button>("VersionBadge")); Capture("history-long-vault"); Console.WriteLine($"History of a file with 30000 lines opens in {opened5}, of the vault in {effort5}"); Assert(quick5 && effort5.Under(4000), "A long history opens slowly");
                Await((Task)Call("LockVault")!); Assert(page5.Visibility == Visibility.Collapsed && list5.ItemsSource is null && detail5.Children.Count == 0 && ((System.Collections.ICollection)Get("allVersions")!).Count == 0 && ((System.Collections.ICollection)Get("restoredVersions")!).Count == 0 && search5.Text == "", "Closing the vault left a history");
            }

            // "Settings": nothing changes before "Apply"; questions about what makes the vault less safe; deleting the history.
            void SettingsPart()
            {
                var keptLayout = CurrentLayout(); string settingsFile = (string)Get("layoutPath")!; string settingsVault = Path.Combine(root, "demo-settings.kdbx");
                var overlay6 = Control<Grid>("SettingsOverlay"); var layer6 = Control<Grid>("SettingsDialogLayer"); var dialog6 = Control<StackPanel>("SettingsDialogBody"); var rows6 = Control<StackPanel>("SettingsRows"); var apply6 = Control<Button>("SettingsApply"); var scroll6 = Control<ScrollViewer>("SettingsScroll");
                string Words6(DependencyObject parent) => string.Join("|", LogicalDescendants<TextBlock>(parent).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
                Button Answer(string text) => Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Single(button => ((TextBlock)button.Content).Text == text);
                bool Asked() => layer6.Visibility == Visibility.Visible; bool Changed6(string tag) { for (DependencyObject? at = Option(tag); at is not null; at = LogicalTreeHelper.GetParent(at)) if (at is Border { Tag: "changed" }) return true; return false; }
                int Marks() => LogicalDescendants<Border>(rows6).Count(border => border.Tag as string == "changed"); bool On(string tag) => ((System.Windows.Controls.Primitives.ToggleButton)Option(tag)).IsChecked == true;
                RenderTargetBitmap Size(string name, int width, int height) { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); void Lay() { for (int pass = 0; pass < 2; pass++) { view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); } } Lay(); FontFit.Look(view, name, Lay); var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file); return bitmap; }
                bool Inside(FrameworkElement element, double width, double height) { var from = element.TranslatePoint(new Point(0, 0), view); var to = element.TranslatePoint(new Point(element.ActualWidth, element.ActualHeight), view); return from.X >= 0 && from.Y >= 0 && to.X <= width + 0.5 && to.Y <= height + 0.5 && element.ActualHeight > 0; }
                // Long pictures of the whole page, below what fits into the window.
                void Whole(string name, int width) { int height = 721; Size(name, width, height); while (scroll6.ScrollableHeight > 0 && height < 3000) { height += (int)scroll6.ScrollableHeight + 1; Size(name, width, height); } Assert(rows6.ActualWidth <= width && LogicalDescendants<FrameworkElement>(rows6).Where(element => element is System.Windows.Controls.Primitives.ButtonBase or ComboBox).All(element => Inside(element, width, height)), "A control leaves the window: " + name); }

                // Before a vault is opened. No line about former versions.
                Assert(Get("session") is null && Control<MenuItem>("SettingsMenuItem").IsEnabled, "A vault is still open"); Set("layout", new WindowLayout()); Set("layoutPath", settingsFile);
                OpenSettings(); Assert(overlay6.Visibility == Visibility.Visible && !apply6.IsEnabled && Marks() == 0 && On("history") && On("versions1") && On("attachments1") && !On("alphabets") && !On("keyboard") && On("save0") && On("name") && On("copies") && On("count2") && !On("disk") && !Words6(rows6).Contains("Накоплено"), "The defaults: " + Words6(rows6));
                Whole("settings-start-wide", 1164); Size("settings-400", 400, 720); Whole("settings-400-whole", 400); Size("settings-400-low", 400, 420); Assert(new[] { "SettingsCancel", "SettingsApply", "SettingsClose" }.All(name => Inside(Control<Button>(name), 400, 420)) && scroll6.ScrollableHeight > 0, "The buttons are not seen in a low window, or the rows do not scroll");
                foreach (string text in new[] { "Хранить историю записей|Сменили пароль — старый останется в истории записи", "10 версий каждой записи и каждого файла", "скан.pdf 800 КБ|останется в истории|видео.mp4 20 МБ|не останется", "tg|→|TG рабочий|ТГ личный", "щкфсду|→|Oracle", "✓ Новый файл записан|✓ Файл проверен|… Замена старого файла", "Включено|demo-vault_v12.kdbx|Выключено|demo-vault.kdbx", "demo-vault_v12.kdbx|хранилище|demo-vault_v11.kdbx|копия|demo-vault_v10.kdbx|копия|demo-vault_v9.kdbx|копия", "v8|v9|v10|v11|v12|v8 удалится" }) Assert(Words6(rows6).Contains(text), "Not on the page: " + text + "\n" + Words6(rows6));

                // Every change marks its row, taking it back clears the mark; the pictures follow the values.
                Click(Control<Button>("SettingsCancel")); var old6 = new WindowLayout { VersionInFileName = false }; Set("layout", old6); OpenSettings();
                Press("alphabets"); Press("keyboard"); Press("save1"); Press("name"); Press("versions3"); Press("attachments2"); Press("count4");
                Assert(Marks() == 7 && Changed6("alphabets") && Changed6("versions0") && apply6.IsEnabled && CurrentLayout() == old6 && !(bool)Get("compact")! && (int)Get("language")! == 0, "The marks or an early change: " + Marks()); string shown6 = Words6(rows6);
                Assert(shown6.Contains("50 версий каждой") && shown6.Contains("v1|v2|v3|…|v10|v11|v12|v1 удалится") && shown6.Contains("demo-vault_v12.kdbx|хранилище") && shown6.Contains("|и ещё 7|"), "The pictures do not follow the values: " + shown6); Whole("settings-changed", 1164);
                Press("history"); Assert(!((UIElement)Option("versions0")).IsEnabled && !((UIElement)Option("attachments0")).IsEnabled && On("versions1") && Words6(rows6).Contains("Старые пароли и тексты не сохраняются"), "The numbers under a setting that is off"); Press("history"); Assert(On("versions3"), "The chosen number was lost"); Press("copies"); Whole("settings-off", 1164); Assert(Words6(rows6).Contains("Новые копии не создаются"), "Copies off"); Press("copies");
                foreach (string back in new[] { "alphabets", "keyboard", "save0", "versions1", "attachments1", "count2", "name" }) Press(back); Assert(Marks() == 0 && !apply6.IsEnabled, "A value that came back is a change");
                Press("name"); Click(Control<Button>("SettingsCancel")); Assert(overlay6.Visibility == Visibility.Collapsed && CurrentLayout() == old6, "Cancel applied something");

                // Closing with changes: the question, from the cross, from Esc and from the closing of the program.
                OpenSettings(); Press("name"); Click(Control<Button>("SettingsClose")); Assert(Asked() && Words6(dialog6).StartsWith("Применить изменения?"), "No question"); Size("settings-close-question", 1164, 721); Click(Answer("Вернуться")); Assert(!Asked() && On("name") && Marks() == 1, "Back lost the change");
                Key(overlay6, "SettingsKeyDown", System.Windows.Input.Key.Escape); Assert(Asked(), "Esc closed without a question"); Key(overlay6, "SettingsKeyDown", System.Windows.Input.Key.Escape); Assert(!Asked() && overlay6.Visibility == Visibility.Visible, "The second Esc"); Click(Control<Button>("SettingsClose")); Click(Answer("Не применять")); Assert(overlay6.Visibility == Visibility.Collapsed && !CurrentLayout().VersionInFileName, "Not applying");
                OpenSettings(); Press("name"); var leaving = (Task<bool>)Call("MayLeave")!; Assert(!leaving.IsCompleted && Asked(), "The program closes without a question"); Click(Answer("Вернуться")); Assert(!Await2(leaving), "Back did not stop the closing"); leaving = (Task<bool>)Call("MayLeave")!; Click(Answer("Применить")); Assert(Await2(leaving) && CurrentLayout().VersionInFileName && WindowLayoutStore.Load(settingsFile).VersionInFileName && overlay6.Visibility == Visibility.Collapsed, "Applying before the program closes");

                // Previous copies only together with the version in the name: without it the switch is off and gray, the row says why, the picture shows no copies.
                bool Free6(string tag) => ((UIElement)Option(tag)).IsEnabled; bool Counts6(bool free) => Enumerable.Range(0, WindowLayout.PastFileChoices.Length).All(n => Free6("count" + n) == free);
                const string why6 = "Предыдущие копии хранилища|Копии создаются, только когда включена настройка «Версия в имени файла»|demo-vault.kdbx|хранилище|Сколько последних копий";
                bool Closed6() => !On("name") && !On("copies") && !Free6("copies") && ((UIElement)Option("copies")).Opacity < 1 && Counts6(false) && Words6(rows6).Contains(why6); bool Open6(int count) => On("name") && On("copies") && Free6("copies") && ((UIElement)Option("copies")).Opacity == 1 && Counts6(true) && On("count" + count) && !Words6(rows6).Contains("только когда включена");
                Set("layout", new WindowLayout { PastFiles = 5 }); OpenSettings(); Assert(Open6(3), "Both settings on: " + Words6(rows6)); Whole("settings-name-on", 1164);
                Press("name"); Assert(Closed6() && Marks() == 1 && Changed6("name"), "The name off: " + Words6(rows6)); Whole("settings-name-off", 1164); Whole("settings-name-off-400", 400); Press("name"); Assert(Open6(3) && Marks() == 0, "The name on again");
                Press("count1"); Press("name"); Assert(Closed6() && Marks() == 1, "A number chosen before"); Press("name"); Assert(Open6(1) && Marks() == 1, "The number chosen before was lost"); Press("count3"); Press("copies"); Press("name"); Assert(Closed6(), "Copies turned off before"); Press("name"); Assert(!On("copies") && Free6("copies") && Counts6(false), "The choice about copies was lost"); Press("copies"); Assert(Open6(3) && Marks() == 0, "Back to the beginning");
                // It takes the copies away, so it is asked about like the copies themselves.
                Press("name"); Apply(); Assert(Asked() && Words6(dialog6).StartsWith("Не добавлять версию в имя файла?|Сейчас|v10|v11|v12|После|v10|v11|v12|v13|Без версии в имени файла программа не создаёт предыдущие копии. Уже созданные останутся в папке."), "The question about the name: " + Words6(dialog6)); Size("settings-ask-name", 1164, 721); Size("settings-ask-name-400", 400, 720); Assert(Inside(Answer("Оставить"), 400, 720) && Inside(Answer("Не добавлять"), 400, 720), "The answers are not seen");
                Click(Answer("Оставить")); Assert(Open6(3) && Marks() == 0 && CurrentLayout().VersionInFileName, "The safe answer"); Press("name"); Apply(); Click(Answer("Не добавлять"));
                Assert(Closed6() && Marks() == 0 && CurrentLayout() == new WindowLayout { PastFiles = 5, VersionInFileName = false } && WindowLayoutStore.Load(settingsFile) is { VersionInFileName: false, KeepPastFiles: true, PastFiles: 5 } && Call("get_PastFilesKept") is 0, "The name is off, the choice of copies is kept: " + CurrentLayout()); Click(Control<Button>("SettingsCancel"));
                OpenSettings(); Assert(Closed6() && Marks() == 0, "Settings already written so: " + Words6(rows6)); Press("name"); Assert(Open6(3) && Marks() == 1, "The former choice did not come back"); Apply(); Assert(!Asked() && CurrentLayout() == new WindowLayout { PastFiles = 5 } && Call("get_PastFilesKept") is 5, "On again: " + CurrentLayout());
                // Fewer copies chosen together with the name: the next save would delete some, so there is a question.
                Set("layout", new WindowLayout { PastFiles = 5, VersionInFileName = false }); Click(Control<Button>("SettingsCancel")); OpenSettings(); Press("name"); Press("count0"); Apply(); Assert(Asked() && Words6(dialog6).StartsWith("Хранить 1 копию хранилища вместо 5?"), "Fewer copies with the name turned on: " + Words6(dialog6)); Click(Answer("Оставить 5")); Click(Control<Button>("SettingsCancel"));

                // The explanation of the history takes the chosen number.
                OpenSettings(); Press("versions3"); Press("help"); string help6 = Words6(dialog6); Assert(Asked() && help6.StartsWith("История записей и файлов|Каждое сохранённое изменение") && help6.Contains("Хранится 50 версий каждой записи") && help6.Contains("Восстановить v.10"), "The explanation: " + help6); Size("settings-help", 1164, 860); Size("settings-help-400", 400, 720); Assert(Inside(Answer("Понятно"), 400, 720), "The button of the explanation is not seen"); Click(Answer("Понятно")); Assert(On("versions3"), "The explanation lost the choice"); Click(Control<Button>("SettingsCancel"));

                // The language: applied at once, remembered for the next start.
                OpenLook(); ((ComboBox)Look("look-language")).SelectedIndex = 4; Assert((int)Get("language")! == 4 && WindowLayoutStore.Load(settingsFile).Language == "es", "The language was not applied"); Call("CloseLook"); OpenSettings(); Assert(Words6(rows6).Contains("Conservar el historial"), "The settings in another language"); Click(Control<Button>("SettingsCancel")); OpenLook(); ((ComboBox)Look("look-language")).SelectedIndex = 0; Call("CloseLook");

                using (var session6 = TestVault.Create(settingsVault, password))
                {
                    string Id6() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)); var mail6 = new VaultItem(Id6(), session6.Folders[1].Id, ItemKind.Login, "Почта Example", "demo@example.com", "Demo-0");
                    session6.SaveItem(mail6); for (int n = 1; n <= 12; n++) session6.SaveChanges(new() { Items = [mail6 with { Password = "Demo-" + n }] }, new SaveOptions { History = new() { Versions = 50 } }); Set("layout", new WindowLayout()); Set("session", session6); Call("EnterWorkspace"); Call("ShowItem", mail6.Id);
                    // One important change: the safe button takes only it back.
                    OpenSettings(); Press("keyboard"); Press("history"); Assert(Words6(rows6).Contains("Накоплено: 12 прежних версий|старые пароли остаются в файле хранилища"), "The number of former versions: " + Words6(rows6)); Size("settings-history-off", 1164, 721); Apply(); string question6 = Words6(dialog6);
                    Assert(Asked() && question6 == "Не хранить историю записей?|Сейчас|v.7|v.8|v.9|v.10|После|v.7|v.8|v.9|v.10|v.11|Когда вы смените пароль или текст, прежний не сохранится. 12 накопленных версий останутся.", "The question: " + question6); Size("settings-ask-history", 1164, 721); Size("settings-ask-history-400", 400, 720); Assert(Inside(Answer("Не хранить"), 400, 720) && Inside(Answer("Оставить историю"), 400, 720), "The answers are not seen");
                    Click(Answer("Оставить историю")); Assert(!Asked() && On("history") && On("keyboard") && !CurrentLayout().SearchOtherLayout, "The safe answer"); Press("keyboard");
                    // Several of them: one window.
                    Set("layout", CurrentLayout() with { HistoryVersions = 50, PastFiles = 10, HistoryAttachmentMegabytes = -1, KeepCopy = true, CopyFolder = @"E:\Копии" }); Click(Control<Button>("SettingsCancel")); OpenSettings(); Press("versions1"); Press("attachments0"); Press("count1"); Press("disk"); Apply(); question6 = Words6(dialog6);
                    Assert(question6.StartsWith("Применить важные изменения?|Хранить 10 версий вместо 50?") && question6.Contains("|Не хранить историю вложений?|") && question6.Contains("|Хранить 2 копии хранилища вместо 10?|") && question6.Contains("После следующего сохранения останутся две копии, самые новые. Остальные удалятся насовсем, мимо корзины.") && question6.Contains(@"Уже записанная останется в папке E:\Копии."), "Several questions: " + question6);
                    Size("settings-ask-many", 1164, 1100); Size("settings-ask-many-400", 400, 720); Assert(Inside(Answer("Вернуться"), 400, 720) && Inside(Answer("Применить всё"), 400, 720), "The answers are not seen"); Click(Answer("Применить всё")); Assert(CurrentLayout() is { HistoryVersions: 10, HistoryAttachmentMegabytes: 0, PastFiles: 2, KeepCopy: false, CopyFolder: @"E:\Копии" } && session6.FormerVersions == 12, "The answer Apply all: " + CurrentLayout()); Click(Control<Button>("SettingsCancel"));
                    foreach (var (from, tag, text) in new[] { (new WindowLayout(), "count0", "Хранить 1 копию хранилища вместо 3?"), (new WindowLayout(), "copies", "Не хранить предыдущие копии?"), (new WindowLayout(), "name", "Не добавлять версию в имя файла?"), (new WindowLayout { PastFiles = 20 }, "count3", "Хранить 5 копий хранилища вместо 20?"), (new WindowLayout { HistoryAttachmentMegabytes = 5 }, "attachments1", "Хранить историю вложений только до 1 МБ?"), (new WindowLayout { HistoryVersions = 20 }, "versions0", "Хранить 5 версий вместо 20?") }) { Set("layout", from); OpenSettings(); Press(tag); Apply(); Assert(Words6(dialog6).StartsWith(text), "The question about " + tag + ": " + Words6(dialog6)); Size("settings-ask-" + tag, 1164, 721); Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Last()); Assert(Marks() == 0, "The safe answer left a change: " + tag); Click(Control<Button>("SettingsCancel")); }
                    foreach (var (from, tag) in new[] { (new WindowLayout { KeepHistory = false, KeepPastFiles = false }, "history"), (new WindowLayout { KeepPastFiles = false }, "copies"), (new WindowLayout { KeepPastFiles = false }, "name"), (new WindowLayout { VersionInFileName = false }, "name"), (new WindowLayout(), "versions3"), (new WindowLayout(), "count5") }) { Set("layout", from); OpenSettings(); Press(tag); Apply(); Assert(!Asked() && !apply6.IsEnabled, "A question about a safer choice: " + tag); Click(Control<Button>("SettingsCancel")); }

                    // Deleting the former versions: its own window, an unsaved edit, gone from the file only after "Save".
                    Set("layout", new WindowLayout { KeepHistory = false }); OpenSettings(); Press("forget"); question6 = Words6(dialog6); Assert(question6.StartsWith("Удалить 12 прежних версий?|Сейчас|После|Это нельзя отменить."), "The question: " + question6); Size("settings-forget", 1164, 721); Click(Answer("Оставить")); Assert(Get("historyForgotten") is false && !Asked(), "Leaving the versions");
                    byte[] file6 = File.ReadAllBytes(settingsVault); Press("forget"); Click(Answer("Удалить")); Assert(Get("historyForgotten") is true && !Words6(rows6).Contains("Накоплено") && !apply6.IsEnabled && overlay6.Visibility == Visibility.Visible, "Deleting"); Click(Control<Button>("SettingsCancel")); Capture("settings-forget-pending");
                    Assert(Control<TextBlock>("SaveState").Text.StartsWith("Не сохранено правок: 1") && VersionShown() == "v.14 → v.15" && File.ReadAllBytes(settingsVault).SequenceEqual(file6) && !Control<Button>("HistoryButton").IsEnabled, "The deletion is not an unsaved edit: " + Control<TextBlock>("SaveState").Text); Click(Control<Button>("SaveStateButton")); Capture("settings-forget-changes"); string changes6 = string.Join("|", Descendants<TextBlock>(Control<Border>("ChangesBox")).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)); Assert(changes6.Contains("История записей и файлов") && changes6.Contains("удалена") && changes6.Contains("12 прежних версий"), "The list of edits: " + changes6); Call("CloseChanges");
                    // Giving up the edits gives them back.
                    Call("ClearPending"); Call("UpdateSaveState"); Assert(session6.FormerVersions == 12 && Control<Button>("HistoryButton").IsEnabled && !Control<Button>("SaveButton").IsEnabled, "The versions did not come back");
                    OpenSettings(); Press("forget"); Click(Answer("Удалить")); Click(Control<Button>("SettingsCancel")); Control<PasswordBox>("PasswordField").Password = "Demo-new"; Assert(VersionShown() == "v.14 → v.15" && Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && session6.FormerVersions == 0 && session6.Version == 15 && session6.GetItem(mail6.Id).Password == "Demo-new" && Get("historyForgotten") is false, "Saving the deletion: " + VersionShown());
                    Click(Control<Button>("VersionBadge")); Capture("settings-forget-history"); string page6 = string.Join("|", Descendants<TextBlock>(Control<FrameworkElement>("HistoryPage")).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)); Assert(page6.Contains("удалены прежние версии: 12") && !page6.Contains("Demo-1"), "The history of the vault: " + page6); Click(Control<Button>("HistoryBack"));

                    // Every language: nothing stays in Russian, nothing leaves the window.
                    Set("layout", new WindowLayout { KeepCopy = true, CopyFolder = root, HistoryVersions = 50, PastFiles = 10 }); session6.SaveItem(mail6 with { Password = "Demo-13" });
                    for (int index = 1; index < languageCount; index++)
                    {
                        SetLanguage(index); OpenSettings(); Whole("settings-language-" + index, 1164); Whole("settings-language-400-" + index, 400); void NoRussian(string what, string text) => Assert(!text.Replace("щкфсду", "").Replace("ТГ", "").Replace("Русский", "").Any(letter => letter is >= 'А' and <= 'я'), "Not translated, language " + index + ", " + what + ": " + text); NoRussian("settings", Words6(rows6));
                        Press("name"); NoRussian("the name off", Words6(rows6)); Whole("settings-name-off-language-" + index, 1164); Whole("settings-name-off-language-400-" + index, 400); Apply(); NoRussian("the question about the name", Words6(layer6)); Size("settings-ask-name-language-" + index, 400, 720); Assert(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().All(button => Inside(button, 400, 720)), "The answers about the name are not seen: " + index); Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Last()); Assert(On("name") && On("copies"), "The safe answer about the name: " + index);
                        Press("help"); NoRussian("help", Words6(layer6)); Size("settings-help-language-" + index, 400, 720); Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Single());
                        Press("history"); NoRussian("off", Words6(rows6)); Press("forget"); NoRussian("forget", Words6(layer6)); Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Last()); Press("copies"); Press("disk"); Apply(); NoRussian("important", Words6(layer6)); Size("settings-ask-language-" + index, 400, 720); Assert(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().All(button => Inside(button, 400, 720)), "The answers are not seen: " + index); Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Last());
                        Press("history"); Press("copies"); Press("disk"); Press("versions0"); Press("attachments0"); Press("count0"); Apply(); NoRussian("fewer", Words6(layer6)); Key(overlay6, "SettingsKeyDown", System.Windows.Input.Key.Escape); Click(Control<Button>("SettingsClose")); NoRussian("close", Words6(layer6)); Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().ElementAt(1)); Assert(overlay6.Visibility == Visibility.Collapsed, "Not closed: " + index);
                    }
                    SetLanguage(0); Await((Task)Call("LockVault")!);
                }

                // The copy on another disk. The "disk" is a folder; it is taken away and given back.
                string home7 = Path.Combine(root, "copy-home"), disk7 = Path.Combine(root, "copy-disk"), other7 = Path.Combine(root, "copy-other"); foreach (string folder in new[] { home7, other7 }) Directory.CreateDirectory(folder); string vault7 = Path.Combine(home7, "demo-vault.kdbx"), copy7 = Path.Combine(disk7, "demo-vault.kdbx");
                var copyBox = Control<Border>("CopyBox"); string Box7() => Words6(copyBox); Task Idle() => (Task)Get("copyTask")!; string? picked7 = null; Set("chooseCopyFolder", (Func<string?>)(() => picked7)); bool Same7(string file) => File.Exists(file) && File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(vault7)); Set("copyWriter", (Func<AtomicVaultFile>)(() => new AtomicVaultFile(busyWait: TimeSpan.FromMilliseconds(100))));
                Set("layout", new WindowLayout { KeepPastFiles = false, VersionInFileName = false }); var made7 = TestVault.Create(vault7, password); var item7 = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), made7.Folders[1].Id, ItemKind.Login, "Почта Example", "demo-0"); made7.SaveItem(item7); Set("session", made7); Call("EnterWorkspace"); Call("ShowItem", item7.Id);
                async Task<bool> Save7(string login) { Control<TextBox>("LoginField").Text = login; bool saved = await (Task<bool>)Call("SaveChanges", new object?[] { null })!; await Idle(); return saved; }
                // Without a folder "Apply" is off; nothing is written before the next save.
                OpenSettings(); Press("disk"); Assert(!apply6.IsEnabled && Words6(rows6).Contains("Папка для копии|Выберите папку"), "A copy without a folder can be applied"); Press("folder"); Assert(!apply6.IsEnabled, "Cancelling the choice of the folder"); Directory.CreateDirectory(disk7); picked7 = disk7 + "\\"; Press("folder"); Assert(apply6.IsEnabled && Words6(rows6).Contains(disk7 + "|Копия запишется после следующего сохранения|Это тот же диск"), "The folder: " + Words6(rows6)); scroll6.ScrollToEnd(); Size("copy-settings", 1164, 721); scroll6.ScrollToEnd(); Size("copy-settings-400", 400, 720); Apply(); Click(Control<Button>("SettingsCancel"));
                Assert(CurrentLayout() is { KeepCopy: true } on7 && on7.CopyFolder == disk7 && Directory.GetFiles(disk7).Length == 0 && Control<TextBlock>("SaveState").Text.StartsWith("Последнее сохранение"), "Turning on wrote something");
                Assert(Await2(Save7("demo-1")) && Same7(copy7) && copyBox.Visibility == Visibility.Collapsed && status.Text == "Хранилище v.3 сохранено, копия записана" && Control<TextBlock>("SaveState").Text.Contains(" · копия v.3 записана · "), "The first copy: " + status.Text + " " + Control<TextBlock>("SaveState").Text); Capture("copy-written");
                Click(Control<Button>("SaveStateButton")); Capture("copy-box-written"); Assert(Box7().Contains("Хранилище и копия записаны") && Box7().Contains("v.3, записана и проверена, " + copy7) && Box7().Contains("Папка на том же диске") && (string)Control<Button>("CopyMain").Content == "Готово", "The window of a written copy: " + Box7()); Click(Control<Button>("CopyMain")); Assert(copyBox.Visibility == Visibility.Collapsed, "The window did not close");
                OpenSettings(); Assert(Words6(rows6).Contains("Последняя копия: v.3, "), "The settings do not know the copy"); Click(Control<Button>("SettingsCancel"));
                // The disk is gone: the vault is saved all the same.
                string away7 = disk7 + "-away"; Directory.Move(disk7, away7); Set("layout", CurrentLayout() with { CopyFolder = disk7 }); Assert(Await2(Save7("demo-2")) && made7.Version == 4 && copyBox.Visibility == Visibility.Visible && status.Text == "Хранилище v.4 сохранено. Копия не записана: папка не найдена" && !Control<Button>("SaveButton").IsEnabled, "Without the folder: " + status.Text); Capture("copy-missing-folder");
                Assert(Box7().Contains("Хранилище сохранено, копия не записана") && Box7().Contains("v.4, сохранено и проверено") && Box7().Contains("v.3 от ") && Box7().Contains(", старее на 1 версию") && Control<TextBlock>("SaveState").Text.Contains("нет копии v.4"), "The window: " + Box7());
                Call("SetCompact", true); Call("ShowCopyBox", true); Capture("copy-missing-compact"); Assert(StripShown().Contains("Сохранено") && StripShown().Contains("нет копии v.4") && copyBox.ActualWidth <= 444, "The compact window: " + StripShown()); Call("SetCompact", false); Call("ShowCopyBox", true); await7();
                void await7() { Click(Control<Button>("CopyMain")); Await(Idle()); } Capture("copy-checked"); Assert(Box7().Contains(": папка не найдена") && copyBox.Visibility == Visibility.Visible, "Checking again: " + Box7());
                // The folder is back: the copy is written by itself.
                Directory.Move(away7, disk7); Await((Task)Call("LookForDisk")!); Assert(Same7(copy7) && Box7().Contains("Хранилище и копия записаны") && Directory.GetFiles(disk7).Length == 1, "The copy was not written when the disk came back: " + Box7()); Call("ShowCopyBox", false);
                // A disk that is not there at all, for the picture of the mockup.
                string letter7 = "QWZYXV".Select(letter => letter + ":\\").First(letter => !Directory.Exists(letter)); Set("layout", CurrentLayout() with { CopyFolder = letter7 + "Копии" }); Await2(Save7("demo-3")); Capture("copy-missing-disk"); Assert(Box7().Contains("диск " + letter7[..2] + " не найден") && Box7().Contains("Подключите диск " + letter7[..2] + ", и копия запишется сама. Если раньше закрыть хранилище") && !Box7().Contains("Последняя"), "Without the disk: " + Box7());
                for (int index = 1; index < languageCount; index++) { SetLanguage(index); Call("ShowCopyBox", true); Capture("copy-language-" + index); Assert(!Box7().Replace("Копии", "").Any(letter => letter is >= 'А' and <= 'я'), "Not translated: " + index + " " + Box7()); } SetLanguage(0);
                // Another folder from the window; the former copy stays where it is.
                picked7 = other7; Click(Control<Button>("CopyOther")); Await(Idle()); Assert(Same7(Path.Combine(other7, "demo-vault.kdbx")) && File.Exists(copy7) && CurrentLayout().CopyFolder == other7 && Box7().Contains("Хранилище и копия записаны"), "Another folder: " + Box7());
                // Closed before the disk is back: written when the vault is opened again.
                Directory.Move(other7, away7); Await2(Save7("demo-4")); Await((Task)Call("LockVault")!); Assert(copyBox.Visibility == Visibility.Collapsed && CurrentLayout().Copies.Any(copy => copy.Owed && copy.Folder == other7) && WindowLayoutStore.Load(settingsFile).Copies.Any(copy => copy.Owed), "The owed copy was forgotten"); Directory.Move(away7, other7);
                Await2((Task<bool>)Call("OpenVault", vault7, password)!); Await(Idle()); Assert(Same7(Path.Combine(other7, "demo-vault.kdbx")) && copyBox.Visibility == Visibility.Collapsed && Control<TextBlock>("SaveState").Text.Contains("копия v.6 записана"), "The owed copy was not written at the opening: " + Control<TextBlock>("SaveState").Text);
                // A slow disk: the window works, the next save gives up the first copy; the program does not wait for ever.
                var slow7 = new ManualResetEventSlim(false); int pieces7 = 0; Set("copyWriter", (Func<AtomicVaultFile>)(() => new AtomicVaultFile(stage => { if (stage == "copy-piece" && Interlocked.Increment(ref pieces7) == 1) slow7.Wait(); }))); Call("ShowItem", item7.Id);
                Control<TextBox>("LoginField").Text = "demo-5"; Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && Get("copying") is true && !(bool)Get("busy")! && Control<TextBlock>("SaveState").Text.Contains("копия v.7 записывается") && !Same7(Path.Combine(other7, "demo-vault.kdbx")), "A slow copy holds the save"); Capture("copy-slow"); Call("ShowCopyBox", true); Capture("copy-slow-box"); Assert(Box7().Contains("копия записывается") && !Control<Button>("CopyMain").IsEnabled, "The window while writing: " + Box7());
                Control<TextBox>("LoginField").Text = "demo-6"; Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!), "The second save waits for the copy"); slow7.Set(); Await(Idle()); Assert(Same7(Path.Combine(other7, "demo-vault.kdbx")) && Directory.GetFiles(other7).Length == 1 && Get("copying") is false && Control<TextBlock>("SaveState").Text.Contains("копия v.8 записана"), "Two saves during one copy: " + Control<TextBlock>("SaveState").Text);
                slow7.Reset(); pieces7 = 0; Control<TextBox>("LoginField").Text = "demo-7"; Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!); var watch7 = System.Diagnostics.Stopwatch.StartNew(); var finish7 = (Task)Call("FinishCopy")!; Await(Task.Delay(200)); Capture("copy-finishing"); Await(finish7); Assert(watch7.ElapsedMilliseconds is > 4500 and < 12000, "The program waited " + watch7.ElapsedMilliseconds); slow7.Set(); Await(Idle()); Assert(Directory.GetFiles(other7).Length == 1 && !Same7(Path.Combine(other7, "demo-vault.kdbx")) && CurrentLayout().Copies.Single(copy => copy.Folder == other7).Owed, "A copy given up left something: " + string.Join(" ", Directory.GetFiles(other7)));
                // The version in the name; turning off leaves the copy.
                Set("copyWriter", (Func<AtomicVaultFile>)(() => new AtomicVaultFile())); Set("layout", CurrentLayout() with { VersionInFileName = true }); Await2(Save7("demo-8")); vault7 = ((VaultSession)Get("session")!).FilePath; Assert(Path.GetFileName(vault7) == "demo-vault_v10.kdbx" && Directory.GetFiles(other7).Single() == Path.Combine(other7, "demo-vault_v10.kdbx") && Same7(Path.Combine(other7, "demo-vault_v10.kdbx")), "The name with the version: " + string.Join(" ", Directory.GetFiles(other7)));
                OpenSettings(); Press("disk"); Apply(); Size("copy-ask-off", 1164, 721); Assert(Words6(dialog6).StartsWith("Не записывать копию на другой носитель?|Сейчас|хранилище|v13|копия|v13|После|хранилище|v14|копия|v13|больше не обновляется"), "The question: " + Words6(dialog6)); Click(Answer("Не записывать")); Click(Control<Button>("SettingsCancel")); Await2(Save7("demo-9")); Assert(Directory.GetFiles(other7).Single() == Path.Combine(other7, "demo-vault_v10.kdbx") && !Control<TextBlock>("SaveState").Text.Contains("копи"), "The copy after turning off: " + Control<TextBlock>("SaveState").Text);
                Await((Task)Call("LockVault")!); made7.Dispose(); Set("layout", keptLayout); Call("UpdateWelcome");
            }

            // The search in former versions, Enter in both directions, the list and the folders (window-search-full.html).
            void SearchPart()
            {
                var kept8 = CurrentLayout(); string settings8 = (string)Get("layoutPath")!; string vault8 = Path.Combine(root, "demo-search.kdbx"); Set("layout", new WindowLayout()); Set("itemSort", ItemSort.NameAscending); Call("ApplySortTexts");
                string Id8() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)); var session8 = TestVault.Create(vault8, password); string home8 = session8.Folders.Single(folder => folder.DisplayName == "Личное").Id, work8 = session8.Folders.Single(folder => folder.DisplayName == "Работа").Id, notes8 = session8.Folders.Single(folder => folder.DisplayName == "Заметки").Id, house8 = Id8();
                var net8 = new VaultItem(Id8(), notes8, ItemKind.Text, "Домашняя сеть.txt", Text: "# Домашняя сеть\nИмя сети: Example Home"); var api8 = new VaultItem(Id8(), work8, ItemKind.Login, "Токен Test API", "test-bot", "x-1", "https://sample.example.com"); var bank8 = new VaultItem(Id8(), home8, ItemKind.Login, "Банк Sample", "demo-user", "x-2", "https://bank.example.com");
                var mail8 = new VaultItem(Id8(), home8, ItemKind.Login, "Почта Example", "sample-user@example.com", "Old-sample-pass", "https://example.com"); var wifi8 = new VaultItem(Id8(), house8, ItemKind.Text, "Роутер.txt", Text: "# Роутер\nМодель: Sample Router 5\nАдрес: http://192.0.2.1"); var repo8 = new VaultItem(Id8(), work8, ItemKind.Login, "Репозиторий Demo", "dev@example.com", "x-3", "https://git.example.com"); var gone8 = new VaultItem(Id8(), work8, ItemKind.Login, "Удалённая sample", "sample");
                session8.SaveChanges(new() { Folders = [new(house8, new("Дом", home8))], Items = [net8, api8, bank8, mail8, wifi8, repo8, gone8] }); // v.2
                mail8 = mail8 with { Login = "demo@example.com", Password = "New-pass-1" }; session8.SaveItem(mail8); mail8 = mail8 with { Text = "Логин сменён после переезда ящика" }; session8.SaveItem(mail8);
                bank8 = bank8 with { Title = "Банк Demo" }; session8.SaveItem(bank8); wifi8 = wifi8 with { Text = wifi8.Text.Replace("Sample Router 5", "Demo Router 7") }; session8.SaveItem(wifi8);
                net8 = net8 with { Text = net8.Text + "\nРоутер: demo-router\n\n# Провайдер\nSample Telecom, договор № 000-111\nЛичный кабинет: https://telecom.example.com\nПоддержка: help@sample.example.com" }; session8.SaveItem(net8); gone8 = gone8 with { Login = "other", Title = "Удалённая" }; session8.SaveItem(gone8); session8.DeleteItem(gone8.Id);
                byte[] disk8 = File.ReadAllBytes(vault8); Set("session", session8); Call("EnterWorkspace");
                var search8 = Control<TextBox>("Search"); var list8 = Control<ListBox>("ItemList"); var counter8 = Control<TextBlock>("SearchCount"); var pane8 = Control<ScrollViewer>("OldScroll"); var editor8 = Control<DockPanel>("Editor"); var pinned8 = Control<Border>("OldPinned"); var brush8 = (SolidColorBrush)Get("oldHeaderBrush")!;
                string Block8(TextBlock block) => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text; string Rows8() => string.Join(" / ", list8.Items.Cast<object>().Select(row => row switch { VaultItem item => item.Title, _ when row.GetType().Name == "ListHeader" => "[" + row.GetType().GetProperty("Text")!.GetValue(row) + "]", _ => ((VaultItem)row.GetType().GetProperty("Item")!.GetValue(row)!).Title + " v." + ((FormerFind)row.GetType().GetProperty("Found")!.GetValue(row)!).Number }));
                object Old8(string title) => list8.Items.Cast<object>().Single(row => row.GetType().Name == "OldFind" && ((VaultItem)row.GetType().GetProperty("Item")!.GetValue(row)!).Title == title); void Settle8() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); string Texts8(DependencyObject parent) => string.Join("|", LogicalDescendants<TextBlock>(parent).Select(Block8)); void Enter8(int step = 1) { Call("StepMatch", step); Settle8(); }
                string Draft8() => (Get("draft") as VaultItem)?.Title ?? "-"; int Flashes() => brush8.HasAnimatedProperties ? 1 : 0; void NoFlash() => brush8.BeginAnimation(SolidColorBrush.ColorProperty, null); Set("animateFlash", (Func<bool>)(() => true)); object? Folder8(string id, string property) => ((Dictionary<string, TreeViewItem>)Get("folderNodes")!)[id].Header is var header ? header!.GetType().GetProperty(property)!.GetValue(header) : null;
                string Folders8() => string.Join(" ", new[] { notes8, home8, house8, work8 }.Select(id => ((bool)Folder8(id, "IsOpen")! ? "!" : (bool)Folder8(id, "IsDimmed")! ? "-" : "") + Folder8(id, "Count")));

                // Without a search: no lines about the folder, no switch of kinds; a file has only its name.
                Assert(Rows8() == "Банк Demo / Домашняя сеть.txt / Почта Example / Репозиторий Demo / Роутер.txt / Токен Test API" && window.FindName("AllCategory") is null && window.FindName("FolderTitle") is null && Control<WrapPanel>("SearchKeys").Visibility == Visibility.Collapsed && Folders8() == "1 2 1 2", "The plain list: " + Rows8() + " " + Folders8());
                foreach (bool narrow in new[] { false, true })
                {
                    Call("SetCompact", narrow); Call("ShowItem", mail8.Id); Capture(narrow ? "attachments-none-compact" : "attachments-none"); var title8 = Control<TextBlock>("AttachmentsTitle"); var part8 = Control<StackPanel>("AttachmentsSection");
                    Assert(title8.Text == "Вложения · 0" && Control<TextBlock>("AttachmentsTotal").Text == "" && Math.Abs(title8.TranslatePoint(new Point(), part8).X) < 0.5 && Math.Abs(title8.TranslatePoint(new Point(), part8).Y) < 0.5, "The heading of the attachments moved: " + title8.TranslatePoint(new Point(), part8));
                }
                Call("SetCompact", false); Call("BackToListClick", null, new RoutedEventArgs());
                Capture("find-plain"); Assert(!Descendants<TextBlock>(list8).Any(block => block.Text.Contains("Текстовый файл")) && !Descendants<TextBlock>(Control<Border>("ListPane")).Any(block => block.IsVisible && block.Text == "Все папки"), "A caption stayed in the list");
                // Two parts of the list; the deleted entry and the passwords are not searched.
                search8.Text = "sample"; Capture("find-list"); Assert(Rows8() == "[Найдено · 2] / Домашняя сеть.txt / Токен Test API / [В старых версиях · 3] / Банк Demo v.2 / Почта Example v.2 / Роутер.txt v.2", "The rows: " + Rows8()); string list8Texts = Texts8Of(list8);
                string Texts8Of(DependencyObject parent) => string.Join("|", Descendants<TextBlock>(parent).Select(Block8)); Assert(list8Texts.Contains("Банк Demo|название: Банк Sample|v.2") && list8Texts.Contains("Почта Example|логин: sample-user@example.com|v.2") && list8Texts.Contains("Роутер.txt|Модель: Sample Router 5|v.2"), "Where it was found: " + list8Texts);
                Assert(counter8.Text == "– / 3" && Control<WrapPanel>("SearchKeys").Visibility == Visibility.Visible && string.Join(" ", LogicalDescendants<TextBlock>(Control<WrapPanel>("SearchKeys")).Select(block => block.Text)) == "Enter следующее Shift+Enter предыдущее" && Folders8() == "1 - - 1", "The counter, the hint or the folders: " + counter8.Text + " " + Folders8());
                foreach (string nothing in new[] { "Old-sample-pass", "x-2", "Удалённая" }) { search8.Text = nothing; Assert(list8.Items.Count == 0 && Control<TextBlock>("SearchNoResults") is { Visibility: Visibility.Visible, Text: "Ничего не найдено." } && counter8.Text == "0", "Found: " + nothing + " " + Rows8()); } Capture("find-nothing"); Enter8(); Enter8(-1); Assert(Flashes() == 0 && Draft8() == "-", "Enter without results did something");

                // Enter: every match of a text, the next item, in a circle; the header flashes when all are passed.
                search8.Text = "sample"; var walk8 = new List<string>(); for (int n = 0; n < 3; n++) { Enter8(); walk8.Add(counter8.Text + " " + Draft8()); } Assert(string.Join(", ", walk8) == "1 / 3 Домашняя сеть.txt, 2 / 3 Домашняя сеть.txt, 3 / 3 Токен Test API" && Flashes() == 0, "Enter: " + string.Join(", ", walk8)); Assert(Folders8() == "1 - - !1", "The folder of the open item: " + Folders8());
                Enter8(); Assert(counter8.Text == "1 / 3" && Draft8() == "Домашняя сеть.txt" && Flashes() == 1 && Folders8() == "!1 - - 1", "The circle or the flash: " + counter8.Text + " " + Flashes()); Capture("find-enter"); NoFlash(); Enter8(-1); Assert(counter8.Text == "3 / 3" && Draft8() == "Токен Test API" && Flashes() == 0, "Shift+Enter from the first: " + counter8.Text); Enter8(-1); Assert(counter8.Text == "2 / 3" && Draft8() == "Домашняя сеть.txt", "Shift+Enter comes to the last match of the text: " + counter8.Text); Enter8(-1); Assert(counter8.Text == "1 / 3", "Shift+Enter: " + counter8.Text);
                search8.Text = "sample-user"; Assert(Rows8() == "[В старых версиях · 1] / Почта Example v.2" && counter8.Text == "0" && Control<TextBlock>("SearchNoResults").Visibility == Visibility.Visible, "Only former versions: " + Rows8() + " " + counter8.Text); Enter8(); Assert(Flashes() == 1 && pane8.Visibility == Visibility.Collapsed, "No flash without present items"); Capture("find-only-old"); NoFlash();
                Set("animateFlash", (Func<bool>)(() => false)); Enter8(); Assert(Flashes() == 0 && brush8.Color == Color.FromRgb(0xFF, 0xD6, 0x5C), "Without animations there is no sign"); var colour8 = System.Diagnostics.Stopwatch.StartNew(); PumpUntil(() => brush8.Color == Color.FromRgb(0xFB, 0xFC, 0xFA), "The colour stayed"); Assert(colour8.ElapsedMilliseconds < 5000, $"The colour stayed for {colour8.ElapsedMilliseconds} ms instead of 700"); Set("animateFlash", (Func<bool>)(() => true));

                // A former version on the right: only to look at; an unsaved edit of the present entry is kept.
                search8.Clear(); Call("ShowItem", mail8.Id); Control<TextBox>("TextField").Text = "несохранённая правка"; search8.Text = "sample"; string before8 = VersionShown(); list8.SelectedItem = Old8("Почта Example"); Settle8(); Capture("find-old"); string old8 = Texts8(pane8);
                Assert(pane8.Visibility == Visibility.Visible && editor8.Visibility == Visibility.Collapsed && old8.Contains("Старая версия v.2 от ") && old8.Contains("Сейчас логин: demo@example.com") && old8.Contains("sample-user@example.com") && !old8.Contains("Old-sample-pass") && Control<Button>("OldPresent").Content is "Нынешняя запись" && Control<TextBox>("OldText").IsReadOnly && Control<TextBox>("OldText").Text == "" && status.Text == "Открыта старая версия v.2. Файл хранилища не меняется", "The former version: " + old8 + " " + status.Text);
                Assert(search8.Text == "sample" && Rows8().StartsWith("[Найдено · 2]") && Equals(list8.SelectedItem, Old8("Почта Example")) && Folders8() == "1 ! - 1" && counter8.Text == "– / 3" && VersionShown() == before8 && Control<TextBlock>("SaveState").Text.StartsWith("Не сохранено правок: 1") && !Control<Button>("GeneratePasswordButton").IsEnabled && File.ReadAllBytes(vault8).SequenceEqual(disk8), "Looking changed something: " + Folders8() + " " + Control<TextBlock>("SaveState").Text + " " + search8.Text + " " + Rows8() + " " + counter8.Text + " " + VersionShown() + " " + before8 + Control<Button>("GeneratePasswordButton").IsEnabled + (Equals(list8.SelectedItem, Old8("Почта Example"))));
                string? copied8 = null; var clipboard8 = Get("writeClipboard"); Set("writeClipboard", (Action<string>)(text => copied8 = text)); var buttons8 = LogicalDescendants<Button>(Control<StackPanel>("OldEntry")).ToArray(); Click(buttons8.First(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Скопировать пароль")); Assert(copied8 == "Old-sample-pass", "The former password is not copied"); Set("writeClipboard", clipboard8); Click(buttons8.Single(button => button.Content is "Показать")); Assert(Texts8(pane8).Contains("Old-sample-pass"), "The former password is not shown");
                Assert(Control<Button>("OldPresent").ActualHeight == Control<Button>("OldRestore").ActualHeight, "The buttons have different heights"); Assert(Texts8(Control<StackPanel>("OldFiles")) == "Вложения · 0", "Words next to the heading: " + Texts8(Control<StackPanel>("OldFiles"))); Click(Control<Button>("OldPresent")); Assert(pane8.Visibility == Visibility.Collapsed && editor8.Visibility == Visibility.Visible && Draft8() == "Почта Example" && Control<TextBox>("TextField").Text == "несохранённая правка" && search8.Text == "sample", "Back to the present entry");
                list8.SelectedItem = Old8("Роутер.txt"); Settle8(); Capture("find-old-file"); Assert(Texts8(pane8).Contains("Сейчас в файле этой строки нет.") && Control<TextBox>("OldText").Text.Contains("Sample Router 5") && Control<Button>("OldPresent").Content is "Нынешний файл" && Folders8() == "1 - ! 1", "The former file: " + Texts8(pane8) + Folders8()); Assert((int)Get("oldMarkup")!.GetType().GetProperty("HitAreas", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Get("oldMarkup"))! == 1, "The match is not marked");
                list8.SelectedItem = Old8("Банк Demo"); Settle8(); Assert(Texts8(pane8).Contains("Сейчас название: Банк Demo"), "The former title: " + Texts8(pane8)); Enter8(); Assert(pane8.Visibility == Visibility.Collapsed && counter8.Text == "1 / 3" && Draft8() == "Домашняя сеть.txt", "Enter from a former version: " + counter8.Text);

                // Another query while a former version is open.
                list8.SelectedItem = Old8("Почта Example"); search8.Text = "sample-u"; Assert(pane8.Visibility == Visibility.Visible && Equals(list8.SelectedItem, Old8("Почта Example")), "The version still has the query"); search8.Text = "router"; Assert(pane8.Visibility == Visibility.Collapsed && editor8.Visibility == Visibility.Visible && Draft8() == "Почта Example", "The version without the query stayed"); search8.Text = "sample"; list8.SelectedItem = Old8("Банк Demo"); search8.Clear(); Assert(pane8.Visibility == Visibility.Collapsed && editor8.Visibility == Visibility.Visible && Draft8() == "Банк Demo", "Clearing the search");
                // Restoring is the same as in the history; after it the entry is among the present ones.
                search8.Text = "sample"; list8.SelectedItem = Old8("Почта Example"); Settle8(); Assert(!Control<Button>("OldRestore").IsEnabled, "An unsaved edit does not stop the restore"); Click(LogicalDescendants<Button>(Control<StackPanel>("OldBlocked")).Single()); Click(Control<Button>("OldRestore")); Settle8(); Capture("find-restored"); Assert(editor8.Visibility == Visibility.Visible && Control<TextBox>("LoginField").Text == "sample-user@example.com" && Control<Border>("RestoredNote").Visibility == Visibility.Visible && Rows8().StartsWith("[Найдено · 3]") && Rows8().Contains("[В старых версиях · 2]") && status.Text.StartsWith("Прежние значения возвращены"), "Restoring: " + Rows8() + " " + status.Text);
                Assert(Await2((Task<bool>)Call("SaveChanges", new object?[] { null })!) && Rows8().Contains("[В старых версиях · 2]"), "After the save: " + Rows8()); search8.Text = "New-pass"; Assert(list8.Items.Count == 0, "A password was found"); search8.Text = "переезда"; Assert(Rows8() == "[В старых версиях · 1] / Почта Example v.4", "The new former version is not searched after the save: " + Rows8());

                // The settings: Enter through former versions; no search in them.
                search8.Text = "sample"; OpenSettings(); Assert(((System.Windows.Controls.Primitives.ToggleButton)Option("former")).IsChecked == true && ((System.Windows.Controls.Primitives.ToggleButton)Option("former-enter")).IsChecked == false, "The defaults of the search"); Control<ScrollViewer>("SettingsScroll").ScrollToVerticalOffset(190); Capture("find-settings"); Press("former"); Assert(!((UIElement)Option("former-enter")).IsEnabled, "Enter through nothing can be chosen"); Press("former"); Press("former-enter"); Apply(); Assert(Control<Grid>("SettingsDialogLayer").Visibility == Visibility.Collapsed, "A question about a harmless setting"); Click(Control<Button>("SettingsCancel"));
                Call("BackToListClick", null, new RoutedEventArgs()); search8.Text = "SAMPLE"; walk8.Clear(); NoFlash(); for (int n = 0; n < 7; n++) { Enter8(); walk8.Add(counter8.Text + (pane8.Visibility == Visibility.Visible ? " old " : " ") + Draft8()); } Assert(string.Join(", ", walk8) == "1 / 6 Домашняя сеть.txt, 2 / 6 Домашняя сеть.txt, 3 / 6 Почта Example, 4 / 6 Токен Test API, 5 / 6 old Банк Demo, 6 / 6 old Роутер.txt, 1 / 6 Домашняя сеть.txt" && Flashes() == 0, "Enter through former versions: " + string.Join(", ", walk8)); Enter8(-1); Assert(counter8.Text == "6 / 6" && pane8.Visibility == Visibility.Visible, "Shift+Enter into the former ones: " + counter8.Text); Capture("find-deep");
                Choose("former"); Assert(pane8.Visibility == Visibility.Collapsed && !Rows8().Contains("старых") && counter8.Text.EndsWith(" / 4"), "The search in former versions stayed: " + Rows8() + counter8.Text); Choose("former"); Choose("former-enter");
                // Both alphabets and the other keyboard layout work in former versions too.
                Choose("alphabets"); search8.Text = "сампле-усер"; Assert(!Rows8().Contains("старых"), "Restored: " + Rows8()); search8.Text = "банк сампле"; Assert(Rows8() == "[В старых версиях · 1] / Банк Demo v.2", "The other alphabet: " + Rows8()); Choose("alphabets"); Choose("keyboard"); search8.Text = "ифтл Ыфьзду"; Assert(list8.Items.Count == 0, "Nothing: " + Rows8()); search8.Text = "Ыфьзду Кщгеук 5"; Capture("find-other-layout"); Assert(Rows8() == "[В старых версиях · 1] / Роутер.txt v.2" && Control<TextBlock>("SearchLayoutHint").Text.Contains("Показано для «sample router 5»"), "The other layout: " + Rows8()); list8.SelectedItem = Old8("Роутер.txt"); Assert(pane8.Visibility == Visibility.Visible && Rows8() == "[В старых версиях · 1] / Роутер.txt v.2", "Opening it lost the correction"); search8.Clear(); Choose("keyboard");

                // The order: two buttons until the program is closed, the setting for the start.
                var byName = Control<System.Windows.Controls.Primitives.ToggleButton>("SortByName"); var byDate = Control<System.Windows.Controls.Primitives.ToggleButton>("SortByDate"); Assert((string)byName.Content == "А→Я" && (string)byDate.Content == "По дате" && byName.IsChecked == true, "The buttons"); Await(Task.Delay(1100)); session8.SaveItem(session8.GetItem(repo8.Id) with { Login = "dev2@example.com" }); Call("RefreshLists");
                Click(byDate); Assert(Rows8().StartsWith("Репозиторий Demo / Почта Example") && byDate.IsChecked == true && byName.IsChecked == false && WindowLayoutStore.Load(settings8).DefaultItemSort == ItemSort.NameAscending && CurrentLayout().DefaultItemSort == ItemSort.NameAscending, "By date: " + Rows8()); Click(byDate); Assert(byDate.IsChecked == true, "A click on the chosen order unchecked it"); search8.Text = "sample"; Capture("find-by-date"); string dated8 = Rows8(); Assert(dated8.StartsWith("[Найдено · 3] / Почта Example / Домашняя сеть.txt / Токен Test API"), "Found by date: " + dated8); Call("BackToListClick", null, new RoutedEventArgs()); search8.Text = "Sample"; Enter8(); Assert(Draft8() == "Почта Example" && counter8.Text == "1 / 4", "Enter by date: " + Draft8() + counter8.Text); search8.Clear();
                Call("RestoreWindowLayout"); Call("ApplySortTexts"); Call("RefreshLists"); Assert(byName.IsChecked == true && Rows8().StartsWith("Банк Demo"), "A start takes the order of the buttons"); PickLook("look-sort1"); Assert(byDate.IsChecked == true && Rows8().StartsWith("Репозиторий Demo") && WindowLayoutStore.Load(settings8).DefaultItemSort == ItemSort.ModifiedNewest, "The new default is not applied at once"); Click(byName); Call("RestoreWindowLayout"); Call("ApplySortTexts"); Call("RefreshLists"); Assert(byDate.IsChecked == true, "A start does not take the setting"); PickLook("look-sort0"); Assert(byName.IsChecked == true, "Back to the alphabet");
                File.WriteAllText(settings8, "{\"ItemSort\":3}"); Call("RestoreWindowLayout"); Assert((ItemSort)Get("itemSort")! == ItemSort.NameAscending && CurrentLayout() is { SearchFormerVersions: true, EnterOpensFormerVersions: false }, "The order of an older program was taken over");

                // The compact window: an item takes the place of the list, the search field stays above it; after "←" the caret is in the search and Enter goes on.
                Call("SetCompact", true); Call("BackToListClick", null, new RoutedEventArgs()); search8.Text = "sample"; Capture("find-compact"); Enter8(); Assert(list8.Visibility == Visibility.Collapsed && search8.IsEnabled && Control<Border>("ListPane").Visibility == Visibility.Visible && Control<Grid>("EditorPane").Visibility == Visibility.Visible && Draft8() == "Домашняя сеть.txt", "The compact window"); Capture("find-compact-item"); Call("BackToListClick", null, new RoutedEventArgs()); Assert(counter8.Text == "1 / 4" && Control<Border>("ListPane").Visibility == Visibility.Visible, "After the way back: " + counter8.Text); Enter8(); Enter8(); Assert(counter8.Text == "3 / 4" && Draft8() == "Почта Example", "Enter does not go on: " + counter8.Text);
                Call("BackToListClick", null, new RoutedEventArgs()); list8.SelectedItem = Old8("Банк Demo"); Capture("find-compact-old"); Assert(pane8.Visibility == Visibility.Visible && Control<Button>("OldBack").Visibility == Visibility.Visible, "No way back from a former version"); Click(Control<Button>("OldBack")); Assert(pane8.Visibility == Visibility.Collapsed && Control<Border>("ListPane").Visibility == Visibility.Visible && search8.Text == "sample", "The way back"); Call("SetCompact", false);

                // Every language, wide and narrow.
                for (int index = 1; index < languageCount; index++)
                {
                    SetLanguage(index); search8.Text = "sample"; list8.SelectedItem = Old8("Роутер.txt"); Settle8(); Capture("find-language-" + index); string all8 = Texts8Of(Control<Border>("ListPane")) + "|" + Texts8(pane8) + Control<Button>("OldPresent").Content + Control<Button>("OldRestore").Content; foreach (string own in new[] { "Домашняя сеть.txt", "Почта Example", "Роутер.txt", "Роутер", "Токен Test API", "Банк Demo", "Банк Sample", "Модель: ", "Адрес: ", "Заметки", "Личное", "Дом", "Работа" }) all8 = all8.Replace(own, "");
                    Assert(!all8.Where(char.IsLetter).Any(letter => letter is >= 'А' and <= 'я' && !"ДПРТБ".Contains(letter)), "Not translated: " + index + " " + all8); list8.SelectedItem = Old8("Банк Demo"); Call("SetCompact", true); Capture("find-compact-language-" + index); Assert(Control<Button>("OldRestore").TranslatePoint(new Point(Control<Button>("OldRestore").ActualWidth, 0), view).X <= 436, "A button leaves the narrow window: " + index); Call("SetCompact", false);
                }
                SetLanguage(0); search8.Clear(); Await((Task)Call("LockVault")!); Assert(Get("formerTexts") is null && Get("oldShown") is null && Control<TextBox>("OldText").Text == "" && Control<StackPanel>("OldEntry").Children.Count == 0, "Closing the vault left former texts"); session8.Dispose();

                // A large vault with a long history: typing does not wait for the former versions.
                string big8 = Path.Combine(root, "demo-search-big.kdbx"); using (var large = TestVault.Create(big8, password))
                {
                    var many = Enumerable.Range(0, 3000).Select(n => new VaultItem(Id8(), large.Folders[1 + n % 3].Id, ItemKind.Login, "Вымышленная запись " + n, "user" + n + "@example.com", "p", "https://site" + n + ".example.com", "заметка " + n)).ToArray(); string body8 = string.Join('\n', Enumerable.Range(0, 3000).Select(n => "вымышленная строка номер " + n)); var texts8 = Enumerable.Range(0, 30).Select(n => new VaultItem(Id8(), large.Folders[1].Id, ItemKind.Text, "Длинный " + n + ".txt", Text: body8)).ToArray();
                    for (int round = 0; round <= 10; round++) large.SaveChanges(new() { Items = [.. many.Select(item => item with { Login = "round" + round + "-" + item.Login }), .. texts8.Select(item => item with { Text = body8.Replace("номер " + (100 + round * 200) + "\n", "редкое" + round + "\n") })] });
                    Set("session", large); Set("layout", new WindowLayout { SearchBothAlphabets = true, SearchOtherLayout = true }); Call("EnterWorkspace"); Capture("find-big"); Console.WriteLine($"Large vault: {large.Items.Count} items, {large.FormerVersions} former versions, {large.FileSize / 1024} KB");
                    Ui.WaitsForSearch = false; bool quick8 = true; var effort8 = new Effort(); long worst = 0, last = 0; var watch8 = new System.Diagnostics.Stopwatch(); foreach (string typed in new[] { "р", "ре", "ред", "редк", "редко", "редкое", "редкое5" }) { watch8.Restart(); effort8.Restart(); search8.Text = typed; quick8 &= effort8.Under(1500); long took = watch8.ElapsedMilliseconds; worst = Math.Max(worst, took); Console.Write(typed + " " + took + " ms, "); Settle8(); }
                    watch8.Restart(); Await((Task)Get("formerTask")!); Settle8(); last = watch8.ElapsedMilliseconds; Assert(Rows8().StartsWith("[В старых версиях · 30]"), "The long search: " + Rows8()[..80]); search8.Text = "редкое"; watch8.Restart(); Await((Task)Get("formerTask")!); long again = watch8.ElapsedMilliseconds; Console.WriteLine($"former versions after {last} ms, the next query after {again} ms");
                    watch8.Restart(); search8.Text = "round3-user2"; long now8 = watch8.ElapsedMilliseconds; Await((Task)Get("formerTask")!); Console.WriteLine($"many results: {now8} ms, all after {watch8.ElapsedMilliseconds} ms, rows {list8.Items.Count}"); Capture("find-big-list"); Assert(list8.Items.Count > 1000, "Many former versions");
                    search8.Text = "строка"; Capture("find-big-now"); watch8.Restart(); Enter8(); Capture("find-big-step"); long first8 = watch8.ElapsedMilliseconds; watch8.Restart(); effort8.Restart(); Enter8(); bool next8 = effort8.Under(1500); Console.WriteLine($"Enter opens a file with 1000 marks in {first8} ms, the next match {watch8.ElapsedMilliseconds} ms, counter {counter8.Text}"); Assert(next8, "Enter is slow"); Assert(quick8, "Typing is slow: " + worst);
                    // The header of former versions is pinned to the bottom of a long list.
                    Ui.WaitsForSearch = true; search8.Text = "user1"; Settle8(); search8.Text = "round10-user1"; Settle8(); Capture("find-pinned-none"); Assert(pinned8.Visibility == Visibility.Collapsed, "Pinned without former versions");
                    Await((Task)Call("LockVault")!);
                }
                Set("layout", new WindowLayout()); var pinVault = TestVault.Create(Path.Combine(root, "demo-pinned.kdbx"), password); var longList = Enumerable.Range(0, 40).Select(n => new VaultItem(Id8(), pinVault.Folders[1].Id, ItemKind.Login, "Demo " + n.ToString("D2"), "sample")).ToArray(); pinVault.SaveItems(longList); pinVault.SaveItems(longList.Take(5).Select(item => item with { Login = "other" }).ToArray()); Set("session", pinVault); Call("EnterWorkspace"); search8.Text = "sample"; Capture("find-pinned"); Settle8(); Capture("find-pinned");
                Assert(pinned8.Visibility == Visibility.Visible && Control<TextBlock>("OldPinnedText").Text == "В старых версиях · 5" && ReferenceEquals(pinned8.Background, brush8) && pinned8.TranslatePoint(new Point(0, pinned8.ActualHeight), view).Y <= 721, "The header is not pinned"); var scroll8 = Descendants<ScrollViewer>(list8).First(); bool Seen8() { view.UpdateLayout(); var row = (ListBoxItem)list8.ItemContainerGenerator.ContainerFromIndex(list8.SelectedIndex); double top = row.TranslatePoint(new Point(), list8).Y; return top >= 0 && top + row.ActualHeight <= list8.ActualHeight + 0.5; } for (int n = 0; n < 20; n++) { Enter8(); Assert(Seen8(), "Enter leaves the row out of sight: " + n + " " + scroll8.VerticalOffset); } Capture("find-pinned-middle"); double place8 = scroll8.VerticalOffset; Assert(place8 > 10 && pinned8.Visibility == Visibility.Visible && Equals(((VaultItem)list8.SelectedItem).Title, "Demo 24"), "The header in the middle of a long list"); var sameRows = list8.ItemsSource; Enter8(); Enter8(-1); Assert(ReferenceEquals(sameRows, list8.ItemsSource) && scroll8.VerticalOffset is var moved8 && Math.Abs(moved8 - place8) <= 1, "Enter builds the list again: " + ReferenceEquals(sameRows, list8.ItemsSource) + " " + scroll8.VerticalOffset + " " + counter8.Text); for (int n = 0; n < 16; n++) Enter8(); Assert(Seen8() && scroll8.VerticalOffset == 0, "The first row is not seen after the circle: " + scroll8.VerticalOffset); Assert(brush8.HasAnimatedProperties, "The end of a long list has no flash"); NoFlash(); scroll8.ScrollToEnd(); Settle8(); Capture("find-pinned-end"); Settle8(); Assert(pinned8.Visibility == Visibility.Collapsed, "The pinned header stayed at the end of the list");
                search8.Clear(); Await((Task)Call("LockVault")!); pinVault.Dispose(); Set("layout", kept8); Set("itemSort", kept8.DefaultItemSort); Call("ApplySortTexts"); Call("UpdateWelcome");
            }

            // The section of one-time codes. The keys are the published test strings of RFC 6238, the clock is stopped.
            void CodesPart()
            {
                string otpVault = Path.Combine(root, "synthetic-otp.kdbx");
                using var otpSession = TestVault.Create(otpVault, password);
                const string otpKey = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // One key is added once, so what is added below has keys of its own.
                const string cloudKey = "MFRGGZDFMZTWQ2LKNNWG23TPOBYXE43U", linkKey = "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP", gameKey = "KRSXG5DLMV4TCMRTGQ2TMNZYHEYDCMRT";
                string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                OtpCode Demo(string title, string login) => new(NewId(), title, login, OtpKey.Parse(otpKey));
                var clock = DateTimeOffset.FromUnixTimeSeconds(1111111109 - 1111111109 % 30 + 12); // 18 seconds are left.
                Set("otpNow", (Func<DateTimeOffset>)(() => clock));
                void Tick(int seconds) { clock = clock.AddSeconds(seconds); Call("UpdateOtpClock"); view.UpdateLayout(); }
                string At(OtpCode code, int steps) => code.Generate(code.StepAt(clock) + steps);

                Set("session", otpSession); Call("EnterWorkspace");
                var otpButton = Control<Button>("OtpSectionButton");
                var otpPane = Control<Grid>("OtpPane");
                var otpList = Control<ItemsControl>("OtpList");
                var saveState = Control<TextBlock>("SaveState");
                Assert(otpPane.Visibility == Visibility.Collapsed && Control<TextBlock>("OtpCount").Text == "0", "The section is open or counted before anything was added");
                Click(otpButton);
                Capture("otp-empty");
                Assert(otpPane.Visibility == Visibility.Visible && Control<Grid>("ItemsArea").Visibility == Visibility.Collapsed &&
                    (string?)otpButton.Tag == "Selected" && Control<Button>("AllFoldersButton").Tag is null &&
                    Control<StackPanel>("OtpEmpty").Visibility == Visibility.Visible && Control<Grid>("OtpTableHeader").Visibility == Visibility.Collapsed,
                    "The empty section is not shown in place of the list and the editor");
                Assert(otpButton.TranslatePoint(new Point(), view).Y < Control<Button>("AllFoldersButton").TranslatePoint(new Point(), view).Y, "The section is not above the folders");

                // Adding in the table: errors, a plain key, a link with everything in it.
                Click(Control<Button>("OtpEmptyAdd"));
                var addTitle = Control<TextBox>("OtpAddTitle"); var addLogin = Control<TextBox>("OtpAddLogin"); var addKey = Control<TextBox>("OtpAddKey");
                var addError = Control<TextBlock>("OtpAddError");
                void Submit() => Click(Control<Button>("OtpAddSubmit"));
                Assert(Control<Border>("OtpAddRow").Visibility == Visibility.Visible && Control<StackPanel>("OtpEmpty").Visibility == Visibility.Collapsed, "No row for adding in the table");
                Submit(); Assert(addError.Text == "Напишите название сайта", "A code without a title: " + addError.Text);
                addTitle.Text = "Почта Example"; addLogin.Text = "demo@example.com";
                Submit(); Assert(addError.Text == "Вставьте ключ с сайта", "A code without a key: " + addError.Text);
                addKey.Text = "GEZD GNBV 0189 1111"; Submit();
                Assert(addError.Text.StartsWith("В ключе лишние знаки"), "A wrong key: " + addError.Text);
                Capture("otp-add-error");
                addKey.Text = "gezd-gnbv gy3t qojq gezd gnbv gy3t qojq"; Submit();
                Assert(Control<Border>("OtpAddRow").Visibility == Visibility.Collapsed && addKey.Text == "" && otpList.Items.Count == 1 &&
                    saveState.Text.StartsWith("Не сохранено правок: 1 · ") && Control<Button>("SaveButton").IsEnabled && otpSession.Codes.Count == 0 &&
                    status.Text == "Код «Почта Example» добавлен. Нажмите «Сохранить», чтобы записать его в файл", "Adding did not become one unsaved edit: " + status.Text);
                Click(Control<Button>("OtpAddButton"));
                addKey.Text = "otpauth://hotp/Example:demo?secret=" + otpKey + "&counter=1";
                Assert(addError.Text.Contains("HOTP") && !addError.Text.Contains(otpKey), "A counter link gave no explanation");
                addKey.Text = "otpauth://totp/Cloud:team@example.net?secret=" + cloudKey + "&issuer=%D0%9E%D0%B1%D0%BB%D0%B0%D0%BA%D0%BE%20Test&digits=8&period=60&algorithm=SHA1";
                Assert(addTitle.Text == "Облако Test" && addLogin.Text == "team@example.net" && addError.Text == "", "A link did not fill the fields");
                Capture("otp-add-link");
                Assert(Control<TextBlock>("OtpHeaderLeft").Text == "18 с", "The timer in the header stands still");
                Submit();
                Assert(otpList.Items.Count == 2 && saveState.Text.StartsWith("Не сохранено правок: 2 · ") && Control<TextBlock>("OtpCount").Text == "2", "The second code was not counted");
                Await((Task)Call("SaveChanges", new object?[] { null })!);
                Assert(otpSession.Codes.Count == 2 && !Control<Button>("SaveButton").IsEnabled && saveState.Text.StartsWith("Последнее сохранение: "), "Save did not write the codes");
                var demoCodes = new[] { ("Банк Demo", "demo-user"), ("Билеты Test", "demo@example.com"), ("Магазин Example", "shop@example.com"), ("Репозиторий Demo", "dev@example.com"), ("Хостинг Sample", "admin@example.org"),
                    ("Личный кабинет очень длинной организации Example", "very.long.address@department.example.com") }.Select(pair => Demo(pair.Item1, pair.Item2)).ToArray();
                otpSession.SaveItems([new VaultItem(NewId(), otpSession.Folders[1].Id, ItemKind.Login, "Запись Example", "entry@example.com")], demoCodes.Select(code => new OtpChange(code.Id, code)).ToArray());
                Call("RefreshLists");

                // Two codes in a row, two buttons. A click on the rest of the row does nothing.
                Tick(0);
                Capture("otp-wide");
                string Titles2() => string.Join("|", otpList.Items.Cast<object>().Select(row => Prop(row, "Title")));
                Assert(Titles2() == "Банк Demo|Билеты Test|Личный кабинет очень длинной организации Example|Магазин Example|Облако Test|Почта Example|Репозиторий Demo|Хостинг Sample", "The codes are not sorted by title: " + Titles2());
                FrameworkElement RowOf(string title)
                {
                    view.UpdateLayout();
                    return (FrameworkElement)otpList.ItemContainerGenerator.ContainerFromItem(otpList.Items.Cast<object>().Single(row => Prop(row, "Title") == title));
                }
                Button RowButton2(string title, string name) => Descendants<Button>(RowOf(title)).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == name + ": " + title);
                string Shown(Button button) => string.Concat(Descendants<TextBlock>(button).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text));
                var mail = otpSession.Codes.Single(code => code.Title == "Почта Example");
                var cloud = otpSession.Codes.Single(code => code.Title == "Облако Test");
                Button Now(string title) => RowButton2(title, "Скопировать текущий код"); Button Next(string title) => RowButton2(title, "Скопировать следующий код");
                Assert(Shown(Now("Почта Example")) == OtpCode.Group(At(mail, 0)) && Shown(Next("Почта Example")) == OtpCode.Group(At(mail, 1)) &&
                    Shown(Now("Облако Test")) == OtpCode.Group(At(cloud, 0)) && At(cloud, 0).Length == 8, "The table shows other codes");
                Assert(Math.Abs(Control<Grid>("OtpTableHeader").ActualWidth - Control<ScrollViewer>("OtpScroll").ViewportWidth) < 1, "The table header is not as wide as the rows");
                Assert(Descendants<Button>(RowOf("Почта Example")).Count() == 3 && Control<TextBlock>("OtpHeaderLeft").Text == "18 с", "A row has other buttons than two codes and the menu, or the timer is wrong");
                Assert(Descendants<TextBlock>(RowOf("Облако Test")).Any(block => block.Text == Prop(otpList.Items[4]!, "LeftText") && block.IsVisible | block.Visibility == Visibility.Visible) &&
                    Prop(otpList.Items[4]!, "LeftText") == $"{60 - clock.ToUnixTimeSeconds() % 60} с", "A code with a period of 60 seconds has no timer of its own");
                copied = null;
                RowOf("Почта Example").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                Assert(copied is null, "A click on the row outside the codes copied something");
                Click(Now("Почта Example"));
                Assert(copied == At(mail, 0) && status.Text == "Код «Почта Example» скопирован в буфер обмена" && Shown(Now("Почта Example")).Contains("Скопирован"), "The current code was not copied: " + status.Text);
                Click(Next("Банк Demo"));
                Capture("otp-copied-next");
                Assert(copied == At(demoCodes[0], 1) && status.Text == "Следующий код «Банк Demo» скопирован. Он начнёт действовать через 18 с" &&
                    Shown(Next("Банк Demo")).Contains("Скопирован") && !Shown(Now("Почта Example")).Contains("Скопирован"), "The next code was not copied: " + status.Text);
                Call("UnmarkCopied");
                Assert(!Shown(Next("Банк Demo")).Contains("Скопирован"), "The mark did not go away");
                clipboardBusy = true; copied = null; Click(Now("Почта Example")); clipboardBusy = false;
                Assert(copied is null && status.Text.StartsWith("Буфер обмена занят") && !Shown(Now("Почта Example")).Contains("Скопирован"), "A busy clipboard was not reported");

                // The last five seconds, then the next period.
                Tick(14);
                Capture("otp-late");
                Assert(((SolidColorBrush)Now("Почта Example").Foreground).Color == Color.FromRgb(0xB3, 0x40, 0x2F) &&
                    ((SolidColorBrush)Next("Почта Example").Background).Color == Color.FromRgb(0xE4, 0xF4, 0xEC) && Control<TextBlock>("OtpHeaderLeft").Text == "4 с", "The last seconds are not marked");
                string expected = At(mail, 1);
                Tick(4);
                Assert(Shown(Now("Почта Example")) == OtpCode.Group(expected) && ((SolidColorBrush)Now("Почта Example").Foreground).Color == Color.FromRgb(0x2F, 0x70, 0x59), "The next code did not become the current one");
                string shownNext = At(mail, 1);
                clock = clock.AddSeconds(30); Click(Next("Почта Example")); // The period changed between drawing and the click.
                Assert(copied == shownNext && status.Text == "Код «Почта Example» скопирован в буфер обмена", "A click at the change of the period copied another code than the shown one");
                Tick(0);

                // Search of the section; ordinary lists and searches know nothing about codes.
                Control<TextBox>("OtpSearch").Text = "SHOP@"; Assert(Titles2() == "Магазин Example", "Search by login failed: " + Titles2());
                Control<TextBox>("OtpSearch").Text = "нет такого"; Assert(otpList.Items.Count == 0 && Control<TextBlock>("OtpNothingFound").Visibility == Visibility.Visible, "An empty search result is not explained");
                Control<TextBox>("OtpSearch").Clear();
                Call("AllFoldersClick", null, new RoutedEventArgs()); Control<TextBox>("Search").Text = "Example"; Assert(Control<ListBox>("ItemList").Items.OfType<VaultItem>().Count() == 1, "The search lists codes"); Control<TextBox>("Search").Clear(); Click(otpButton);
                Call("ShowItem", otpSession.Items.Single().Id);
                Assert(otpPane.Visibility == Visibility.Collapsed && otpList.Items.Count == 0 && Control<TextBox>("TitleField").Text == "Запись Example", "Opening an item did not leave the section");
                Assert(Control<ListBox>("ItemList").Items.Count == 1 && Control<TextBlock>("AllFoldersCount").Text == "1" &&
                    Control<TextBlock>("OtpCount").Text == "8", "Codes are counted among the entries");
                Click(otpButton);
                Call("AllFoldersClick", null, new RoutedEventArgs());
                Assert(otpPane.Visibility == Visibility.Collapsed && (string?)Control<Button>("AllFoldersButton").Tag == "Selected", "All folders did not leave the section");
                Click(otpButton);

                // The menu of a row: rename, show the key, delete. Everything waits for Save and can be taken back.
                var otpOverlay = Control<Grid>("OtpOverlay");
                var caption = Control<TextBlock>("OtpDialogCaption");
                void Menu(string title, string item)
                {
                    Set("otpMenuRow", otpList.Items.Cast<object>().Single(row => Prop(row, "Title") == title));
                    Control<MenuItem>(item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                }
                Assert((string)Control<MenuItem>("OtpMenuRename").Header == "Переименовать" && (string)Control<MenuItem>("OtpMenuShowKey").Header == "Показать ключ" &&
                    (string)Control<MenuItem>("OtpMenuDelete").Header == "Удалить", "The menu of a code is incomplete");
                Menu("Банк Demo", "OtpMenuRename");
                Assert(otpOverlay.Visibility == Visibility.Visible && Control<TextBox>("OtpDialogTitle").Text == "Банк Demo" && Control<TextBox>("OtpDialogLogin").Text == "demo-user", "Rename does not show the names");
                Capture("otp-rename");
                Control<TextBox>("OtpDialogTitle").Text = " "; Click(Control<Button>("OtpDialogMain"));
                Assert(otpOverlay.Visibility == Visibility.Visible && Control<TextBlock>("OtpDialogError").Text == "Напишите название сайта", "An empty title was accepted");
                Control<TextBox>("OtpDialogTitle").Text = "Банк Sample"; Click(Control<Button>("OtpDialogMain"));
                Assert(otpOverlay.Visibility == Visibility.Collapsed && Titles2().StartsWith("Банк Sample|") && saveState.Text.StartsWith("Не сохранено правок: 1") &&
                    otpSession.Codes.Any(code => code.Title == "Банк Demo"), "Rename did not wait for Save");
                Menu("Банк Sample", "OtpMenuRevert");
                Assert(Titles2().StartsWith("Банк Demo|") && !Control<Button>("SaveButton").IsEnabled, "Rename was not taken back");

                Menu("Облако Test", "OtpMenuShowKey");
                var keyText = Control<TextBlock>("OtpDialogKeyText");
                Assert(caption.Text == "Ключ: Облако Test" && !keyText.Text.Any(char.IsLetterOrDigit) && Control<Border>("OtpDialogWarning").Visibility == Visibility.Visible, "The key is not hidden behind a warning");
                Capture("otp-key-hidden");
                Click(Control<Button>("OtpDialogSecond"));
                Assert(keyText.Text.Replace(" ", "") == cloudKey && Control<TextBlock>("OtpDialogSettings").Text == "SHA-1 · цифр: 8 · период: 60 с", "The key or its settings are not shown");
                Click(Control<Button>("OtpDialogSecond")); Assert(!keyText.Text.Any(char.IsLetterOrDigit), "The key was not hidden again");
                Click(Control<Button>("OtpDialogMain")); Assert(otpOverlay.Visibility == Visibility.Collapsed && keyText.Text == "", "Closing left the key");

                Menu("Билеты Test", "OtpMenuDelete");
                Capture("otp-delete");
                Assert(caption.Text == "Удалить код «Билеты Test»?" && Control<TextBlock>("OtpDialogText").Text.StartsWith("Сначала отключите вход по коду"), "Deleting has no reminder");
                Click(Control<Button>("OtpDialogSecond")); Assert(otpList.Items.Count == 8, "Cancel deleted the code");
                Menu("Билеты Test", "OtpMenuDelete"); Click(Control<Button>("OtpDialogMain"));
                Assert(otpList.Items.Count == 7 && otpSession.Codes.Count == 8 && saveState.Text.StartsWith("Не сохранено правок: 1") && Control<TextBlock>("OtpDeletedText").Text == "Удалено, ещё не сохранено: Билеты Test" &&
                    status.Text == "Код «Билеты Test» удалён. До сохранения файл не изменится", "Deleting did not wait for Save");
                Capture("otp-deleted");
                Click(Control<Button>("OtpUndeleteButton"));
                Assert(otpList.Items.Count == 8 && !Control<Button>("SaveButton").IsEnabled && Control<Border>("OtpDeletedStrip").Visibility == Visibility.Collapsed, "A deleted code did not come back");
                Menu("Билеты Test", "OtpMenuDelete"); Click(Control<Button>("OtpDialogMain"));
                Await((Task)Call("SaveChanges", new object?[] { null })!);
                using (var check = VaultSession.Open(otpVault, password))
                    Assert(check.Codes.Count == 7 && check.Codes.All(code => code.Title != "Билеты Test") && check.Items.Count == 1, "Deleting was not saved");

                // A picture with a QR code: pages of websites drawn in memory, from which the code is read and shown before adding.
                {
                    string Link(string site, string login) => $"otpauth://totp/{Uri.EscapeDataString(site)}:{login}?secret={linkKey}&issuer={Uri.EscapeDataString(site)}&algorithm=SHA1&digits=6&period=30";
                    BitmapSource CodeImage(string text, bool inverted)
                    {
                        var bits = new ZXing.QrCode.QRCodeWriter().encode(text, ZXing.BarcodeFormat.QR_CODE, 0, 0,
                            new Dictionary<ZXing.EncodeHintType, object> { [ZXing.EncodeHintType.MARGIN] = 4, [ZXing.EncodeHintType.ERROR_CORRECTION] = ZXing.QrCode.Internal.ErrorCorrectionLevel.M });
                        const int module = 8;
                        int side = bits.Width * module;
                        var pixels = new byte[side * side];
                        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++) pixels[y * side + x] = (byte)(bits[x / module, y / module] != inverted ? 20 : 250);
                        return BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, pixels, side);
                    }
                    // A page: a header, columns of text, coloured boxes and codes of the given size, scaled as a browser does it.
                    BitmapSource Page(int width, int height, double zoom, bool dark, params (string Text, double X, double Y, double Size, bool Inverted)[] codes)
                    {
                        var visual = new DrawingVisual();
                        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                        using (var draw = visual.RenderOpen())
                        {
                            Brush back = dark ? new SolidColorBrush(Color.FromRgb(24, 26, 32)) : Brushes.White, ink = dark ? Brushes.Gainsboro : Brushes.Black;
                            draw.DrawRectangle(back, null, new Rect(0, 0, width, height));
                            draw.PushTransform(new ScaleTransform(zoom, zoom));
                            draw.DrawRectangle(new SolidColorBrush(Color.FromRgb(47, 112, 89)), null, new Rect(0, 0, width, 56));
                            for (int y = 80, line = 0; y < height / zoom; y += 22, line++)
                                for (int x = 30; x < width / zoom; x += 420)
                                {
                                    var text = new FormattedText($"Example account security settings, line {line}, column {x}: scan the code or enter the key", System.Globalization.CultureInfo.InvariantCulture,
                                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, ink, 1) { MaxTextWidth = 390, MaxLineCount = 1 };
                                    draw.DrawText(text, new Point(x, y));
                                    if (line % 9 == 4) draw.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb((byte)(line * 37), 140, (byte)(x / 9))), new Pen(ink, 1), new Rect(x + 60, y - 20, 90, 34), 6, 6);
                                }
                            foreach (var code in codes)
                            {
                                draw.DrawRectangle(code.Inverted ? back : Brushes.White, null, new Rect(code.X - 8, code.Y - 8, code.Size + 16, code.Size + 16));
                                draw.DrawImage(CodeImage(code.Text, code.Inverted), new Rect(code.X, code.Y, code.Size, code.Size));
                            }
                        }
                        var page = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                        page.Render(visual); page.Freeze();
                        return page;
                    }
                    string clubLink = Link("Клуб Sample", "club-demo"), otherLink = Link("Музей Test", "museum@example.com");
                    BitmapSource? onClipboard = null; string? clipText = null; string[]? clipFiles = null; int reads = 0;
                    Set("clipboardPicture", (Func<BitmapSource?>)(() => { reads++; return onClipboard; })); Set("clipboardText", (Func<string?>)(() => clipText)); Set("clipboardFiles", (Func<string[]?>)(() => clipFiles));
                    var finder = assembly.GetType("EasyPassVault.App.QrPicture")!.GetMethod("Find", [typeof(BitmapSource)])!;
                    QrFindings Find(BitmapSource picture) => (QrFindings)finder.Invoke(null, [picture])!;
                    var pages = new (string Name, Func<BitmapSource> Make, int Codes)[]
                    {
                        ("1920x1080", () => Page(1920, 1080, 1, false, (clubLink, 760, 400, 200, false)), 1),
                        ("3840x2160", () => Page(3840, 2160, 2, false, (clubLink, 760, 400, 200, false)), 1),
                        ("small code, 110 points", () => Page(1920, 1080, 1, false, (clubLink, 1210, 700, 110, false)), 1),
                        ("zoom 125 %", () => Page(1920, 1080, 1.25, false, (clubLink, 500, 300, 180, false)), 1),
                        ("zoom 150 %", () => Page(1920, 1080, 1.5, false, (clubLink, 500, 300, 180, false)), 1),
                        ("dark page", () => Page(1920, 1080, 1, true, (clubLink, 760, 400, 200, false)), 1),
                        ("inverted code", () => Page(1920, 1080, 1, true, (clubLink, 760, 400, 200, true)), 1),
                        ("two codes", () => Page(1920, 1080, 1, false, (clubLink, 300, 400, 200, false), (otherLink, 1100, 500, 180, false)), 2),
                        ("cut code", () => new CroppedBitmap(Page(1920, 1080, 1, false, (clubLink, 760, 400, 200, false)), new Int32Rect(400, 200, 460, 600)), 0),
                        ("no code", () => Page(1920, 1080, 1, false), 0),
                        ("plain link", () => Page(1920, 1080, 1, false, ("https://example.com/private?token=1", 760, 400, 200, false)), 0),
                    };
                    var problems = new Dictionary<string, string?>();
                    foreach (var (name, make, codes) in pages)
                    {
                        var findings = Find(make());
                        Assert(findings.Codes.Count == codes, $"QR code: {name}: found {findings.Codes.Count} instead of {codes}");
                        problems[name] = findings.Problem;
                    }
                    Assert(problems["cut code"]!.StartsWith("QR-код не найден") && problems["no code"]!.StartsWith("QR-код не найден") && problems["plain link"]!.StartsWith("Это QR-код не для входа"), "The refusals are mixed up");

                    void Paste(string what, bool taken = true)
                    {
                        Assert((bool)Call("PasteIntoOtp")! == taken, "Ctrl+V: " + what);
                        PumpUntil(() => !(bool)Get("busy")!, "The picture was not read in time: " + what);
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    }
                    byte[] beforePaste = File.ReadAllBytes(otpVault);
                    onClipboard = pages[0].Make();
                    Paste("a page");
                    var foundCode = Control<TextBlock>("OtpFoundCode");
                    Assert(otpOverlay.Visibility == Visibility.Visible && caption.Text == "Код найден" && Control<Border>("OtpFoundBox").Visibility == Visibility.Visible &&
                        foundCode.Text == OtpCode.Group(At(mail with { Key = OtpKey.Parse(linkKey) }, 0)) && Control<StackPanel>("OtpDialogFields").Visibility == Visibility.Collapsed && !Control<Button>("SaveButton").IsEnabled,
                        "The code from the picture is not shown before adding: " + caption.Text + " " + foundCode.Text);
                    Capture("otp-found");
                    Click(Control<Button>("OtpDialogSecond"));
                    Assert(otpOverlay.Visibility == Visibility.Collapsed && otpList.Items.Count == 7 && !Control<Button>("SaveButton").IsEnabled && Get("otpFound") is null && foundCode.Text == "", "Cancel added the code or left it in memory");
                    Paste("the page again"); Click(Control<Button>("OtpDialogMain"));
                    Assert(otpList.Items.Count == 8 && Titles2().Contains("Клуб Sample") && saveState.Text.StartsWith("Не сохранено правок: 1") && File.ReadAllBytes(otpVault).SequenceEqual(beforePaste), "The code was not added, or the file was written at once");
                    Menu("Клуб Sample", "OtpMenuDelete"); Click(Control<Button>("OtpDialogMain"));

                    onClipboard = pages[7].Make();
                    Paste("two codes");
                    var choices = Control<ItemsControl>("OtpChoiceList");
                    Capture("otp-choose");
                    Assert(choices.Items.Count == 2 && Control<TextBlock>("OtpDialogText").Text == "Найдено кодов: 2. Какой добавить?" && Control<Button>("OtpDialogMain").Visibility == Visibility.Collapsed, "There is no choice between two codes");
                    Click(Descendants<Button>(choices).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Музей Test (museum@example.com)"));
                    Assert(caption.Text == "Код найден" && Control<TextBox>("OtpDialogTitle").Text == "Музей Test", "Choosing did not show the code");
                    Click(Control<Button>("OtpDialogSecond"));

                    // A link without a name: the name is asked for.
                    onClipboard = Page(1000, 700, 1, false, ($"otpauth://totp/demo?secret={linkKey}", 400, 250, 160, false));
                    Paste("a code without a name");
                    Assert(Control<StackPanel>("OtpDialogFields").Visibility == Visibility.Visible, "The missing name is not asked for");
                    Click(Control<Button>("OtpDialogMain"));
                    Assert(otpOverlay.Visibility == Visibility.Visible && Control<TextBlock>("OtpDialogError").Text == "Напишите название сайта", "A code without a name was added");
                    Click(Control<Button>("OtpDialogSecond"));

                    // Refusals open the form with an explanation; nothing is added.
                    foreach (var (picture, text) in new[] { (pages[9].Make(), "QR-код не найден. Увеличьте страницу или выделите только код"), (pages[10].Make(), "Это QR-код не для входа по коду. Его содержимое не открывалось"),
                        (Page(1000, 700, 1, false, ("otpauth-migration://offline?data=CjEKCkhlbGxvId6tvu8SGEV4YW1wbGU6YWxpY2VAZ29vZ2xlLmNvbRoHRXhhbXBsZSABKAEwAhABGAEgACjr4JKK", 400, 250, 200, false)), "Это код переноса из Google Authenticator") })
                    {
                        onClipboard = picture; Paste(text);
                        Assert(Control<Border>("OtpAddRow").Visibility == Visibility.Visible && addError.Text.StartsWith(text) && !addError.Text.Contains("example.com") && otpList.Items.Count == 7, "A refusal is not explained: " + addError.Text);
                    }
                    Capture("otp-add-picture");
                    Click(Control<Button>("OtpAddCancel"));

                    // Text on the clipboard: a key or a link goes into the form, anything else is not touched or shown.
                    reads = 0; clipText = clubLink; Paste("a link");
                    Assert(addKey.Text == clubLink && addTitle.Text == "Клуб Sample" && reads == 0, "A pasted link did not fill the form");
                    Click(Control<Button>("OtpAddCancel"));
                    clipText = "gezd gnbv gy3t qojq"; Paste("a key"); Assert(addKey.Text == clipText, "A pasted key did not go into the form"); Click(Control<Button>("OtpAddCancel"));
                    clipText = "Fictional-clipboard-password!"; onClipboard = null; Paste("other text");
                    Assert(Control<Border>("OtpAddRow").Visibility == Visibility.Collapsed && status.Text.StartsWith("В буфере обмена нет картинки") && !status.Text.Contains("Fictional"), "Other text from the clipboard was shown");
                    clipText = null;

                    // A picture file: chosen with the button; a damaged one is explained.
                    string pagePath = Path.Combine(root, "synthetic-page.png");
                    var pageEncoder = new PngBitmapEncoder(); pageEncoder.Frames.Add(BitmapFrame.Create(pages[0].Make()));
                    using (var stream = File.Create(pagePath)) pageEncoder.Save(stream);
                    string? picked = null; Set("pickOtpPicture", (Func<string?>)(() => picked));
                    Click(Control<Button>("OtpAddButton")); Click(Control<Button>("OtpAddPicture"));
                    Assert(Control<Border>("OtpAddRow").Visibility == Visibility.Visible && otpOverlay.Visibility == Visibility.Collapsed, "Cancelling the choice of a file did something");
                    picked = pagePath; Click(Control<Button>("OtpAddPicture"));
                    PumpUntil(() => otpOverlay.Visibility == Visibility.Visible, "The chosen file was not read");
                    Assert(caption.Text == "Код найден" && Control<TextBox>("OtpDialogTitle").Text == "Клуб Sample", "The chosen file gave another code");
                    Click(Control<Button>("OtpDialogSecond"));
                    picked = Path.Combine(root, "broken.png"); File.WriteAllText(picked, "not a picture");
                    Click(Control<Button>("OtpAddButton")); Click(Control<Button>("OtpAddPicture"));
                    PumpUntil(() => addError.Text.Length > 0, "A damaged file was not explained");
                    Assert(addError.Text.StartsWith("Не удалось прочитать картинку"), "A damaged file: " + addError.Text);
                    Click(Control<Button>("OtpAddCancel"));
                    clipFiles = [pagePath]; Paste("a copied file"); Assert(caption.Text == "Код найден", "A copied picture file was not read"); Click(Control<Button>("OtpDialogSecond")); clipFiles = null;
                    onClipboard = pages[0].Make();
                }

                // The narrowest wide window and the compact view.
                view.Measure(new Size(930, 600)); view.Arrange(new Rect(0, 0, 930, 600)); view.UpdateLayout();
                Assert(Control<Button>("OtpAddButton").TranslatePoint(new Point(Control<Button>("OtpAddButton").ActualWidth, 0), view).X <= 930, "The header of the section does not fit into the narrowest window");
                Call("SetCompact", true);
                Capture("otp-compact");
                var otpPicker = Control<ComboBox>("OtpFolderPicker");
                Assert(otpPane.ActualWidth == 444 && ((FolderInfo)otpPicker.SelectedItem).Name == "Authenticator (OTP)" && otpPicker.SelectedIndex == 0 && otpPicker.IsVisible | otpPicker.Visibility == Visibility.Visible &&
                    Control<Button>("OtpPlusButton").Visibility == Visibility.Visible && Control<Grid>("OtpWideHeader").Visibility == Visibility.Collapsed, "The compact section is incomplete");
                Assert(Descendants<Button>(RowOf("Почта Example")).Count() == 2, "A compact row has other buttons than the code and the menu");
                Click(Now("Почта Example"));
                Capture("otp-compact-copied");
                Assert(copied == At(mail, 0), "The compact row did not copy the current code");
                Call("UnmarkCopied");
                Tick((int)(26 - clock.ToUnixTimeSeconds() % 30)); Capture("otp-compact-late");
                Assert(otpList.Items.Cast<object>().Count(row => (bool)row.GetType().GetProperty("IsLate")!.GetValue(row)!) >= 6, "The last seconds are not marked in the compact window");
                Click(Control<Button>("OtpPlusButton"));
                Assert(otpOverlay.Visibility == Visibility.Visible && caption.Text == "Добавить код" && Control<Border>("OtpAddRow").Visibility == Visibility.Collapsed, "The compact window has no dialog for adding");
                Control<TextBox>("OtpDialogTitle").Text = "Игры Example"; Control<TextBox>("OtpDialogKey").Text = "GEZDGNBV"; Click(Control<Button>("OtpDialogMain"));
                Assert(Control<TextBlock>("OtpDialogError").Text == "Ключ слишком короткий. Скопируйте его целиком", "A short key was accepted");
                Capture("otp-compact-add");
                Assert((bool)Call("PasteIntoOtp")!, "The dialog of the compact window does not take a picture");
                PumpUntil(() => caption.Text == "Код найден", "The picture was not read in the compact window");
                Capture("otp-compact-found");
                Click(Control<Button>("OtpDialogSecond")); Click(Control<Button>("OtpPlusButton"));
                Control<TextBox>("OtpDialogTitle").Text = "Игры Example";
                Control<TextBox>("OtpDialogKey").Text = gameKey; Click(Control<Button>("OtpDialogMain"));
                Assert(otpOverlay.Visibility == Visibility.Collapsed && otpList.Items.Count == 8 && Control<TextBox>("OtpDialogKey").Text == "" && saveState.Text.StartsWith("Есть правки"), "The dialog did not add the code");
                Menu("Игры Example", "OtpMenuDelete"); Click(Control<Button>("OtpDialogMain"));
                Assert(otpList.Items.Count == 7 && !Control<Button>("SaveButton").IsEnabled, "Deleting a code that was never saved left an edit");
                otpPicker.SelectedIndex = 1;
                Assert(otpPane.Visibility == Visibility.Collapsed && Control<Border>("ListPane").Visibility == Visibility.Visible && Control<ComboBox>("CompactFolderPicker").SelectedIndex == 1, "The compact picker did not leave the section");
                Control<ComboBox>("CompactFolderPicker").SelectedIndex = 0;
                Assert(otpPane.Visibility == Visibility.Visible, "The compact picker did not open the section");
                Call("SetCompact", false);

                // Every language: the texts change with the section open, long ones stay inside the window.
                for (int index = 0; index < languageCount; index++)
                {
                    SetLanguage(index);
                    Capture("otp-language-" + index);
                    Assert(index == 0 || !Descendants<TextBlock>(otpPane).Any(block => block.IsVisible && block.Text is "Следующий" or "Код"), "The section is not translated: " + index);
                }
                SetLanguage(0);

                // Closing the vault with a typed key, a shown key and copied marks: nothing stays.
                Click(Control<Button>("OtpAddButton")); addTitle.Text = "Незаконченный"; addKey.Text = otpKey;
                Menu("Почта Example", "OtpMenuShowKey"); Click(Control<Button>("OtpDialogSecond"));
                Await((Task)Call("LockVault")!);
                Assert(otpOverlay.Visibility == Visibility.Collapsed && otpPane.Visibility == Visibility.Collapsed && otpList.ItemsSource is System.Collections.ICollection { Count: 0 } && keyText.Text == "" &&
                    addTitle.Text == "" && addKey.Text == "" && Control<Border>("OtpAddRow").Visibility == Visibility.Collapsed && Control<TextBlock>("OtpCount").Text == "" &&
                    otpPicker.ItemsSource is null && Get("otpDialogCode") is null && Get("otpMenuRow") is null && !((DispatcherTimer)Get("otpClock")!).IsEnabled, "Closing the vault left codes, keys or windows of the section");
                Set("otpNow", (Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));
            }

            using var closingSession = VaultSession.Open(vaultPath, password);
            Set("session", closingSession); Call("EnterWorkspace");
            bool closed = false;
            window.Closed += (_, _) => closed = true;
            window.Close();
            Assert(closed && Control<Grid>("Welcome").Visibility == Visibility.Collapsed,
                "Closing an unchanged vault switched to the welcome screen or delayed closing");
            FontFit.Report(Path.Combine(root, "fonts.txt")); ThemeAudit.Report(root);
            Console.WriteLine($"PASS {longRun} ({longWatch.Elapsed.TotalSeconds:0.0} s)");
            Console.WriteLine("PASS WPF: attachments (list, drop zone, preview from memory, remove, warning), busy indicator, password generator, heading and separator lines, manual save, saved status, revert, blank draft, both categories, reopen, lock cleanup, header menu, compact view, one-click copy, folder menu, sorting, recent files, versions, version of the vault (header, strip, setting, files), safe saving (button, steps, waiting, reasons, another folder), past files, damaged file, history (file, entry, vault, search, settings), one-time codes (table, both codes, adding, QR codes, menu, compact view, languages, cleanup), two-line header, expiry dates, list of unsaved changes, settings window (marks, questions, narrow view, languages, deleting the history), copy on another disk (missing, back, slow, another folder), search (former versions, Enter in both directions, order, folders, large vault)");
            Console.WriteLine("Offscreen UI renders: " + root);
            app.Shutdown(); return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL UI " + ex.GetBaseException().GetType().Name + ": " + ex.GetBaseException().Message + "\n" + ex.GetBaseException().StackTrace);
            return 1;
        }
    }
}

/// <summary>Keyboard events need a presentation source; this one has no window and nothing on screen.</summary>
internal sealed class OffscreenSource : PresentationSource
{
    private Visual? root;
    public override Visual? RootVisual { get => root; set => root = value; }
    public override bool IsDisposed => false;
    protected override CompositionTarget? GetCompositionTargetCore() => null;
}
