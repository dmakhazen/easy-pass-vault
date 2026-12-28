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
using static ImportSamples;

/// <summary>The window "Import codes": every state of the mockup, drawn off the screen. No camera, network, clipboard or dialogs.</summary>
internal static class OtpImportTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    public static void Run(Window window, FrameworkElement view, string root, string password)
    {
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Import: " + message); }
        object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
        object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
        object? Property(string name) => window.GetType().GetProperty(name, Hidden)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
        T Control<T>(string name) => (T)window.FindName(name);
        void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        void Pump(Func<bool> done, string message)
        {
            for (var limit = DateTime.UtcNow.AddSeconds(60); !done() && DateTime.UtcNow < limit; Thread.Sleep(10)) Idle();
            Assert(done(), message);
        }
        IEnumerable<T> Parts<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is UIElement { Visibility: not Visibility.Visible }) continue;
                if (child is T match) yield return match;
                foreach (var nested in Parts<T>(child)) yield return nested;
            }
        }
        int width = 1000, height = 600;
        void Arrange() { for (int i = 0; i < 2; i++) { view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); Idle(); } }
        void Capture(string name)
        {
            Arrange(); FontFit.Look(view, "import " + name, Arrange);
            int scale = name.Contains('-') && !char.IsDigit(name[0]) ? 1 : 2; // The pictures for the mockup are twice as sharp.
            var bitmap = new RenderTargetBitmap(width * scale, height * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, "import-" + name + ".png")); encoder.Save(file);
        }
        var overlay = Control<Grid>("OtpImportOverlay");
        static string Words(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;
        string Seen(DependencyObject? from = null) => string.Join("\n", Parts<TextBlock>(from ?? overlay).Select(Words));
        Button Tagged(string tag, DependencyObject? from = null) => Parts<Button>(from ?? overlay).First(button => Equals(button.Tag, tag));
        void Click(ButtonBase button) { Assert(button.IsEnabled, "a click on a disabled button: " + button.Tag); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Arrange(); }
        void Follow(string tag) { Parts<TextBlock>(overlay).SelectMany(block => block.Inlines).OfType<Hyperlink>().First(link => Equals(link.Tag, tag)).DoClick(); Arrange(); }
        void Way(int index) { Call("ChooseImportWay", Enum.ToObject(window.GetType().GetNestedType("ImportWay", BindingFlags.NonPublic)!, index)); Arrange(); }
        void Await(Task task) { Pump(() => task.IsCompleted, "a task did not end"); task.GetAwaiter().GetResult(); }
        Task<bool> Leave() { var left = (Task<bool>)Call("LeaveOtpImport")!; Arrange(); return left; }
        void SetLanguage(int index) => Call("SetLanguage", index);
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

        string path = Path.Combine(root, "demo-vault.kdbx");
        var vault = TestVault.Create(path, password);
        vault.SaveChanges(new() { Codes = new[] { ("Банк Demo", "demo-user", "BANKDEMOBANKDEMO"), ("Магазин Example", "shop@example.com", "SHOPSHOPSHOPSHOP") }.Select(code => new OtpChange(NewId(), null) is var change
            ? change with { Code = new(change.Id, code.Item1, code.Item2, OtpKey.Parse(code.Item3)) } : change).ToArray() });
        Set("layout", new WindowLayout { VersionInFileName = false }); Set("session", vault);
        string libraries = Path.Combine(root, "camera-libraries");
        Set("cameraLibraries", new CameraLibraryStore(libraries, (_, _) => throw new System.Net.Http.HttpRequestException("no network in tests")));
        Set("otpNow", (Func<DateTimeOffset>)(() => DateTimeOffset.FromUnixTimeSeconds(1_798_000_012)));
        string? clipText = null; BitmapSource? clipPicture = null; string[]? clipFiles = null; int cleared = 0; string? shownInExplorer = null, pickedFile = null, pickedPicture = null;
        var sites = new List<Uri>();
        Set("clipboardText", (Func<string?>)(() => clipText)); Set("clipboardPicture", (Func<BitmapSource?>)(() => clipPicture)); Set("clipboardFiles", (Func<string[]?>)(() => clipFiles));
        Set("clearClipboard", (Action)(() => cleared++)); Set("showInExplorer", (Action<string>)(file => shownInExplorer = file)); Set("openInBrowser", (Action<Uri>)sites.Add);
        Set("pickImportFile", (Func<string?>)(() => pickedFile)); Set("pickOtpPicture", (Func<string?>)(() => pickedPicture));
        string? before = null; var cameras = new List<Camera>(); Exception? failure = null;
        var openCamera = window.GetType().GetField("openCamera", Hidden)!;
        Func<ICamera> make = () => { if (failure is not null) throw failure; var camera = new Camera(() => Volatile.Read(ref before)); lock (cameras) cameras.Add(camera); return camera; };
        var anyWay = System.Linq.Expressions.Expression.Parameter(openCamera.FieldType.GetGenericArguments()[0]);
        openCamera.SetValue(window, System.Linq.Expressions.Expression.Lambda(openCamera.FieldType, System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(make)), anyWay).Compile());
        string first = Export(20, 0, 2, Mail, Repository, Hosting), second = Export(20, 1, 2, Bank, new("team@example.net", "Облако Test", [1]), Token);

        SetLanguage(0); Call("EnterWorkspace"); if ((bool)Get("compact")!) Call("SetCompact", false);
        Arrange();
        Call("OpenOtpSection"); Arrange();
        Assert(Control<Button>("OtpImportButton") is { Visibility: Visibility.Visible, Content: "Импорт" }, "no button in the header");

        // The words on the picture of the camera and the button under it are inside of the window, without scrolling.
        void CameraFits(string where)
        {
            Arrange();
            var box = (FrameworkElement)Get("importBox")!; var words = (FrameworkElement)((FrameworkElement)Get("importMessage")!).Parent; var button = Tagged("main");
            var picture = (FrameworkElement)Get("importPicture")!; var place = (FrameworkElement)((FrameworkElement)picture.Parent).Parent;
            Assert(picture.ActualHeight > 100 && picture.ActualHeight <= place.ActualHeight + 1 && picture.ActualWidth <= place.ActualWidth + 1, where + ": the picture of the camera is cut");
            foreach (var part in new[] { words, button }) Assert(part.TranslatePoint(new Point(0, part.ActualHeight), box).Y <= box.ActualHeight, where + ": the picture of the camera pushes the rest out of the window");
        }

        // 1. Opened.
        void Open() { Click(Control<Button>("OtpImportButton")); Assert(overlay.Visibility == Visibility.Visible, "the window did not open"); }
        Open(); Capture("1-open");
        Assert(Seen().Contains("Пока пусто. Коды появятся здесь") && Seen().Contains("Программа прочитает QR-код с экрана телефона.") && Seen().Contains("Скачать 14 МБ") && Seen().Contains("Скачать 41 МБ") && Seen().Contains("Камера выключена") && !Tagged("save").IsEnabled, "the first state: " + Seen());

        // 3, 4. What to do on the phone.
        Follow("look"); Capture("3-look");
        Assert(Seen().Contains("Покажите QR-код камере") && !((UIElement)Get("importPage")!).IsEnabled, "the hint about the phone");
        Click(Tagged("ok")); Follow("keep"); Capture("4-keep");
        Assert(Seen().Contains("Не удалите коды с телефона") && Seen().Contains("Закройте приложение") && Parts<TextBlock>(overlay).Count(block => block.Text == "Выбрать") == 7, "the hint about keeping the codes");
        Click(Tagged("ok")); Assert(((UIElement)Get("importPage")!).IsEnabled, "the window stays locked after a hint");

        // 2. The camera reads two QR codes; two other edits wait for saving.
        var folders = window.GetType().GetMethod("AddFolder", Hidden, [typeof(string), typeof(string)])!;
        Assert(Tagged("main").Content is TextBlock { Text: "Включить камеру" }, "no button for the camera");
        Click(Tagged("main"));
        Pump(() => Get("importPixels") is not null, "the pictures of the camera are not shown");
        Capture("2a-camera-on"); Assert(Seen().Contains("Поднесите QR-код к камере") && Seen().Contains("Выключить камеру"), "the camera is on and it is not said");
        Volatile.Write(ref before, "https://example.com/private?token=1");
        Pump(() => Seen().Contains("Это QR-код не для входа по коду"), "a foreign QR code is not explained"); Assert(!Seen().Contains("example.com/private"), "the contents of a foreign QR code are shown");
        Volatile.Write(ref before, first);
        Pump(() => Seen().Contains("Прочитан QR-код 1 из 2. На телефоне нажмите «Next» (далее)"), "the first QR code: " + Seen());
        CameraFits("one of two"); Capture("2b-camera-read"); Assert(!Seen().Contains("Не хватает") && Seen().Contains("Готово к сохранению · 3"), "the codes are not in the list at once");
        Volatile.Write(ref before, second);
        Pump(() => Seen().Contains("Прочитаны все QR-коды: 2 из 2.\nКамера выключена."), "the second QR code: " + Seen());
        Pump(() => cameras[0].Closed == 1, "the camera stays on");
        Assert(Get("importPixels") is null && ((Image)Get("importPicture")!).Source is null, "the last picture stays");
        Set("historyForgotten", false);
        var pendingFolders = Get("pendingFolders"); folders.Invoke(window, ["Проект", vault.Folders[0].Id]); folders.Invoke(window, ["Архив", vault.Folders[0].Id]);
        Call("OpenOtpSection"); Call("BuildImportCodes"); Capture("2-done");
        Assert(Seen().Contains("Не сохранятся · 3") && Seen().Contains("Уже есть") && Seen().Contains("Ошибка в ключе") && Seen().Contains("Не поддерживается") && Seen().Contains("Вместе с кодами сохранятся другие правки: 2") && Seen().Contains("Сохранить коды · 3") && Seen().Contains("Прочитать ещё QR-код"), "all codes are read: " + Seen());

        // One is left out, then closing asks.
        var boxes = Parts<CheckBox>(overlay).ToArray();
        void Tick(CheckBox box) { box.IsChecked = !box.IsChecked; box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Arrange(); }
        Assert(boxes.Length == 3 && boxes.All(box => box.IsChecked == true), "the codes are not ticked");
        Tick(boxes[1]); Assert(Seen().Contains("Сохранить коды · 2") && Parts<CheckBox>(overlay).ElementAt(1).IsChecked == false, "leaving a code out");
        Tick(Parts<CheckBox>(overlay).ElementAt(1));
        var leaving = Leave(); Capture("9-question");
        Assert(!leaving.IsCompleted && Seen().Contains("Закрыть без сохранения?") && Seen().Contains("Прочитанные коды (3) в хранилище не попадут."), "closing does not ask");
        Click(Tagged("back")); Assert(leaving is { IsCompleted: true, Result: false } && overlay.Visibility == Visibility.Visible && Seen().Contains("Сохранить коды · 3"), "going back lost the codes");
        byte[] unchanged = File.ReadAllBytes(path);
        leaving = Leave(); Click(Tagged("leave"));
        Assert(leaving.Result && overlay.Visibility == Visibility.Collapsed && overlay.Children.Count == 0 && Get("importList") is null && (int)Property("PendingCount")! == 2 && File.ReadAllBytes(path).SequenceEqual(unchanged), "closing without saving left something");
        Set("pendingFolders", pendingFolders); ((System.Collections.IDictionary)pendingFolders!).Clear(); Call("UpdateSaveState");

        // Only a part of the export: what is missing is named; the camera is turned off by hand, by another way and by closing.
        Open(); string third = Export(30, 0, 4, Mail), fourth = Export(30, 3, 4, Hosting);
        Volatile.Write(ref before, third); Click(Tagged("main")); Pump(() => Seen().Contains("Прочитан QR-код 1 из 4."), "one of four");
        Volatile.Write(ref before, fourth); Pump(() => Seen().Contains("Прочитано QR-кодов: 2 из 4. Не хватает: 2, 3"), "the missing ones are not named: " + Seen());
        Click(Tagged("main")); Capture("10-missing");
        Assert(Seen().Contains("Камера выключена") && Seen((DependencyObject)Get("importFooter")!).Contains("Не хватает: 2, 3") && Seen().Contains("Включить камеру"), "turned off with a part of the export");
        Pump(() => cameras[1].Closed == 1, "the button does not turn the camera off");
        Volatile.Write(ref before, null); Click(Tagged("main")); Pump(() => cameras.Count == 3 && cameras[2].Reads > 1, "the camera is not on again"); Way(4); Pump(() => cameras[2].Closed == 1, "another way does not turn the camera off");
        Way(1); Click(Tagged("main")); Pump(() => cameras.Count == 4 && cameras[3].Reads > 1, "the second way does not turn the camera on");
        leaving = Leave(); Click(Tagged("leave")); Pump(() => cameras[3].Closed == 1, "closing does not turn the camera off");
        Open();
        foreach (var (problem, text) in new[] { (CameraProblem.NotFound, "Камера не найдена."), (CameraProblem.NotAllowed, "Windows не разрешает включить камеру."), (CameraProblem.Busy, "Камера занята другой программой."), (CameraProblem.Failed, "Камера не включилась.") })
        {
            failure = new CameraException(problem, "private text");
            Click(Tagged("main")); Pump(() => Seen().Contains(text), "a problem of the camera is not explained: " + text);
            Assert(Seen().Contains("Включить камеру") && !Seen().Contains("private text"), "after a problem the camera cannot be turned on again");
        }
        Capture("11-no-camera"); failure = null;

        // 7. A library for the camera: an error of the network, then files as if they were downloaded.
        Way(3); Capture("7-library");
        Assert(Seen().Contains("Скачайте библиотеку OpenCV с сайта nuget.org. На диске нужно 100 МБ.") && Seen().Contains("под камерой будет кнопка «Удалить библиотеку OpenCV»") && Seen().Contains("Скачать 41 МБ"), "the library: " + Seen());
        Follow("www.nuget.org"); Assert(sites.Single().AbsoluteUri == "https://www.nuget.org/packages/OpenCvSharp4.runtime.win", "the link leads elsewhere");
        Click(Tagged("main")); Pump(() => Seen().Contains("Библиотека не скачалась. Проверьте интернет"), "no network is not explained");
        var waiting = new TaskCompletionSource<Stream>();
        Set("cameraLibraries", new CameraLibraryStore(libraries, (_, cancel) => { cancel.Register(() => waiting.TrySetCanceled()); return waiting.Task; }));
        Click(Tagged("main")); Pump(() => Get("importDownload") is not null, "nothing is downloaded"); Call("ShowDownloaded", 0.4); Capture("7b-download"); Assert(Seen().Contains("Скачивается: 41 МБ") && Seen().Contains("Отмена"), "the download is not shown");
        Click(Tagged("main")); Pump(() => Get("importDownload") is null, "the download cannot be cancelled"); Arrange(); Assert(Seen().Contains("Скачать 41 МБ") && !Seen().Contains("не скачалась"), "after cancelling");
        var store = new CameraLibraryStore(libraries); Set("cameraLibraries", store);
        void Pretend() { Directory.CreateDirectory(store.FolderOf(CameraLibrary.Microsoft)); foreach (var file in CameraLibrary.Microsoft.Files) using (var stream = File.Create(store.PathOf(CameraLibrary.Microsoft, file))) stream.SetLength(file.Bytes); }
        Pretend(); Way(2); Call("BuildImportWays"); Capture("7c-installed");
        Assert(Seen().Contains("Скачано, на диске 28 МБ") && Seen().Contains("Удалить библиотеку Microsoft (28 МБ)") && Seen().Contains("Удалить библиотеку Microsoft автоматически после импорта") && Seen().Contains("Включить камеру"), "a downloaded library: " + Seen());
        Click(Tagged("delete")); Pump(() => !Directory.Exists(libraries) && Seen().Contains("Скачайте библиотеку Microsoft"), "the library was not deleted");
        Pretend(); Await(Leave()); Pump(() => !Directory.Exists(libraries), "the library was not deleted after closing");
        Pretend(); Open(); Await(Leave()); Await((Task)Get("importCleanup")!); Thread.Sleep(50); Assert(store.IsInstalled(CameraLibrary.Microsoft), "a library that was kept on purpose was deleted"); store.Uninstall(CameraLibrary.Microsoft);

        // 5. A picture: chosen, pasted, without a code, not a picture.
        BitmapSource Bitmap(string? text) { var frame = Picture(text, 900, 700); var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Pixels, frame.Width * 4); bitmap.Freeze(); return bitmap; }
        void Read() { Idle(); Pump(() => !(bool)Get("busy")!, "the picture was not read"); Idle(); Arrange(); }
        Open(); Way(4); pickedPicture = Path.Combine(root, "export.png");
        using (var file = File.Create(pickedPicture)) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Bitmap(Export(40, 0, 1, Mail, Repository, Hosting)))); encoder.Save(file); }
        Click(Tagged("picture")); Read(); Capture("5-picture"); Assert(Seen().Contains("Готово к сохранению · 3") && Seen().Contains("или перетащите картинку сюда"), "the picture: " + Seen());
        clipPicture = Bitmap(second); Assert((bool)Call("PasteIntoImport")!, "Ctrl+V was not taken"); Read(); Assert(Seen().Contains("Не сохранятся · 3") && Seen().Contains("Не хватает: 1"), "a pasted picture");
        clipPicture = Bitmap(null); Call("PasteIntoImport"); Read(); Assert(Seen().Contains("QR-код не найден."), "an empty picture is not explained");
        clipPicture = null; Call("PasteIntoImport"); Arrange(); Assert(Seen().Contains("В буфере обмена нет картинки"), "an empty clipboard is not explained");
        clipFiles = [path]; Call("PasteIntoImport"); Read(); Assert(Seen().Contains("Не удалось прочитать картинку"), "a file of another kind is not explained");
        leaving = Leave(); Click(Tagged("leave"));

        // 6. A text and a file.
        Open(); Way(5);
        TextBox Field() => Parts<TextBox>(overlay).Single();
        Field().Text = "Просто письмо без кодов\nи без ключей"; Pump(() => Seen().Contains("Кодов в этом тексте не нашлось"), "a foreign text is not explained"); Assert(Field().Text == "", "the pasted text stays");
        foreach (char c in "Secret: DEMODEMODEMODEMO") Field().AppendText(c.ToString()); Idle(); Assert(Field().Text.Length > 0 && !Seen().Contains("Готово"), "a key was read before it was typed to the end"); Field().Clear();
        string json = Path.Combine(root, "otp.json"); File.WriteAllText(json, Json()); pickedFile = path; Click(Tagged("file")); Assert(Seen().Contains("Кодов в этом файле не нашлось"), "a foreign file is not explained");
        pickedFile = Path.Combine(root, "nothing.json"); Click(Tagged("file")); Assert(Seen().Contains("Не удалось прочитать файл"), "a missing file is not explained");
        pickedFile = json; Click(Tagged("file")); Capture("6-text");
        Assert(Seen().Contains("Готово к сохранению · 3") && Seen().Contains("Не сохранятся · 3") && Seen().Contains("Текст или файл otp.json из программы extract_otp_secrets, а также ссылки otpauth://"), "the file: " + Seen());
        Follow("github.com"); Assert(sites[^1].AbsoluteUri == "https://github.com/scito/extract_otp_secrets", "the link to the program");

        // 8. Saved: the codes are in the file, the user is told about otp.json.
        unchanged = File.ReadAllBytes(path); Assert(vault.Codes.Count == 2 && (int)Property("PendingCount")! == 0, "something was changed before saving");
        void Save() { Click(Tagged("save")); Pump(() => !(bool)Get("busy")! && overlay.Visibility == Visibility.Collapsed, "saving did not end"); Idle(); Arrange(); }
        int version = vault.Version; Save(); Capture("8-saved");
        var status = Control<TextBlock>("Status"); var notes = Control<StackPanel>("OtpImportNotes"); var rows = Control<ItemsControl>("OtpList").Items.Cast<object>().ToArray();
        Assert(status.Text == $"Добавлено кодов: 3. Сохранено и проверено: v.{version + 1}" && ((SolidColorBrush)Control<Border>("StatusLine").Background).Color == Color.FromRgb(0xE4, 0xF4, 0xEC), "the line at the bottom: " + status.Text);
        Assert(rows.Length == 5 && rows.Count(row => (bool)row.GetType().GetProperty("IsImported")!.GetValue(row)!) == 3 && (int)Property("PendingCount")! == 0, "the new rows are not marked");
        Assert(Seen(notes).Contains("обязательно удалите этот файл: ключи в файле не зашифрованы.") && Seen(notes).Contains(json), "nothing is said about the file: " + Seen(notes));
        using (var check = VaultSession.Open(path, password)) Assert(check.Codes.Count == 5 && check.Codes.Single(code => code.Title == "Почта Example").Generate(58000000) == OtpGenerator.Generate(Mail.Secret, 58000000, 6, OtpAlgorithm.Sha1), "the codes are not in the file");
        Click(Tagged("show", notes)); Assert(shownInExplorer == json && File.Exists(json), "the file is not shown in its folder"); Click(Tagged("seen", notes)); Assert(notes.Children.Count == 0, "the note stays");
        status.Text = "Другое"; Assert(((SolidColorBrush)Control<Border>("StatusLine").Background).Color == Color.FromRgb(0xF1, 0xF4, 0xEF), "the line at the bottom stays green");

        // The same again: nothing new. A text from the clipboard: the user can clear it.
        Open(); Way(5); clipText = Text + "\nName: Музей Test:guide\nSecret: MUSEUMTESTMUSEUM\n"; Field().Text = clipText; Pump(() => Seen().Contains("Готово к сохранению · 1"), "a pasted text: " + Seen());
        Assert(Seen().Contains("Не сохранятся · 6") && Field().Text == "", "the codes of the last import are not recognized: " + Seen());
        Save(); Assert(Seen(notes).Contains("Этот текст остался в буфере обмена.") && vault.Codes.Count == 6, "nothing is said about the clipboard"); Capture("8b-clipboard");
        Click(Tagged("clear", notes)); Assert(cleared == 1 && notes.Children.Count == 0 && status.Text == "Буфер обмена очищен", "the clipboard was not cleared");

        // Saving fails: the codes wait among the edits, the file stays, and the note about otp.json comes only after a good save.
        File.WriteAllText(json, "[{\"name\":\"late@example.com\",\"secret\":\"LATELATELATELATE\",\"issuer\":\"Клуб Test\",\"type\":\"totp\"}]");
        Open(); Way(5); Click(Tagged("file")); unchanged = File.ReadAllBytes(path);
        byte[] foreign = [.. unchanged, 0]; File.WriteAllBytes(path, foreign); // Another program changed the file meanwhile.
        Save(); Assert(vault.Codes.Count == 6 && (int)Property("PendingCount")! == 1 && File.ReadAllBytes(path).SequenceEqual(foreign) && notes.Children.Count == 0 && Control<Grid>("SaveFailureOverlay").Visibility == Visibility.Visible, "a failed save lost the codes or changed the file");
        Call("CloseSaveFailure"); File.WriteAllBytes(path, unchanged); Await((Task)Call("SaveChanges", new object?[] { null })!); Arrange();
        Assert(vault.Codes.Count == 7 && Seen(notes).Contains("otp.json"), "the second try did not save the codes");

        // A text in the field that is not read yet: the codes are saved without a question, and the window stays with this text.
        const string typed = "otpauth://totp/Typed:later?secret=TYPEDTYPEDTYPEDA";
        void Type(string text) { foreach (char letter in text) Field().AppendText(letter.ToString()); Arrange(); }
        void SaveOpen() { Click(Tagged("save")); Pump(() => !(bool)Get("busy")!, "saving did not end"); Idle(); Arrange(); }
        int marked() => Control<ItemsControl>("OtpList").Items.Cast<object>().Count(row => (bool)row.GetType().GetProperty("IsImported")!.GetValue(row)!);
        File.WriteAllText(json, "[{\"name\":\"a@example.com\",\"secret\":\"KEEPAKEEPAKEEPAA\",\"issuer\":\"Театр Test\",\"type\":\"totp\"},{\"name\":\"b@example.com\",\"secret\":\"KEEPBKEEPBKEEPBB\",\"issuer\":\"Парк Test\",\"type\":\"totp\"}]");
        Open(); Way(5); Type(typed); Click(Tagged("file")); Assert(Field().Text == typed && Seen().Contains("Готово к сохранению · 2"), "the file takes the typed text away: " + Seen());
        var park = Parts<CheckBox>(overlay).Last(); park.IsChecked = false; park.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Arrange(); Assert(Seen().Contains("Готово к сохранению · 1"), "a code is not left out");
        version = vault.Version; SaveOpen(); Capture("8c-saved-open");
        Assert(overlay.Visibility == Visibility.Visible && Field().Text == typed && !(bool)Get("busy")! && vault.Codes.Count == 8 && vault.Version == version + 1 && (int)Property("PendingCount")! == 0, "saving with a typed text");
        Assert(!Seen().Contains("Закрыть без сохранения?") && !Seen().Contains("Театр Test") && Seen().Contains("Парк Test") && Seen().Contains("Готово к сохранению · 0") && Parts<CheckBox>(overlay).Single().IsChecked == false && !Tagged("save").IsEnabled, "the list after saving: " + Seen());
        Assert(status.Text == $"Добавлено кодов: 1. Сохранено и проверено: v.{version + 1}", "the line at the bottom: " + status.Text); using (var check = VaultSession.Open(path, password)) Assert(check.Codes.Count == 8 && check.Codes.Any(code => code.Title == "Театр Test"), "the code is not in the file");
        // The same file once more: the saved code is known. The text is finished, read and saved; then nothing keeps the window.
        Click(Tagged("file")); Assert(Seen().Contains("Не сохранятся · 1") && Seen().Contains("Уже есть") && Field().Text == typed, "a saved code is offered again: " + Seen());
        // A failed save: its window lies over the import, and the text stays under it.
        Type("\n\n"); Pump(() => Seen().Contains("Готово к сохранению · 1") && Field().Text == "", "the finished text is not read: " + Seen()); Type("otpauth://"); unchanged = File.ReadAllBytes(path); File.WriteAllBytes(path, [.. unchanged, 0]);
        SaveOpen(); Capture("8c-failed-open"); var failed = Control<Grid>("SaveFailureOverlay"); var parent = (Panel)failed.Parent; Assert(failed.Visibility == Visibility.Visible && ReferenceEquals(parent, overlay.Parent) && parent.Children.IndexOf(failed) > parent.Children.IndexOf(overlay) && vault.Codes.Count == 8 && (int)Property("PendingCount")! == 1 && Field().Text == "otpauth://", "a failed save with a typed text");
        File.WriteAllBytes(path, unchanged); Click(Control<Button>("FailureRetry")); Pump(() => !(bool)Get("busy")! && (int)Property("PendingCount")! == 0, "the second try did not end"); Arrange();
        Assert(vault.Codes.Count == 9 && overlay.Visibility == Visibility.Visible && Field().Text == "otpauth://" && failed.Visibility != Visibility.Visible, "the second try took the text away"); Assert(marked() == 2 && Seen(notes).Contains(json), "both saves are not told about: " + marked() + Seen(notes));
        // The camera way is on the screen: the text still counts. Without a text the window closes as before.
        Way(4); park = Parts<CheckBox>(overlay).Single(); park.IsChecked = true; park.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Arrange(); SaveOpen(); Assert(overlay.Visibility == Visibility.Visible && vault.Codes.Count == 10, "the text of another way is forgotten"); Way(5); Assert(Field().Text == "otpauth://", "the text is lost with another way");
        var asked = Leave(); Assert(!asked.IsCompleted && Seen().Contains("Введённое, но не добавленное пропадёт."), "the text is given up without a question"); Click(Tagged("leave")); Assert(overlay.Visibility == Visibility.Collapsed && marked() == 3, "the import does not close");
        Open(); Way(5); Type("  "); Field().Text = "otpauth://totp/Space:x?secret=SPACESPACESPACEA"; Pump(() => Seen().Contains("Готово к сохранению · 1"), "a pasted text"); Type("  "); Save(); Assert(vault.Codes.Count == 11 && marked() == 1, "spaces keep the window open");

        // Every language, wide and narrow: all is translated and nothing leaves its place.
        string latin = Export(50, 0, 3, new("demo@example.com", "Mail Example", Bytes("AAAADEMOAAAADEMO")), new("Hosting Sample:admin@example.org", "", Bytes("BBBBDEMOBBBBDEMO")), new("team@example.net", "Cloud Test", [1]), Token with { Issuer = "Token Demo" }, new("late@example.com", "Club Test", Bytes("LATELATELATELATE")));
        void Whole(string where, int language)
        {
            Arrange();
            foreach (var block in Parts<TextBlock>(overlay).Where(block => block.ActualWidth > 0))
            {
                string words = Words(block);
                Assert(language == 0 || !words.Any(c => c is >= 'А' and <= 'я'), $"{where}: not translated: {words}");
                var bounds = block.TransformToAncestor(overlay).TransformBounds(new Rect(block.RenderSize));
                Assert(bounds.Left >= -0.5 && bounds.Right <= overlay.ActualWidth + 0.5, $"{where}: outside of the window: {words}");
                if (block.TextTrimming == TextTrimming.None && VisualTreeHelper.GetParent(block) is FrameworkElement parent && parent is not Canvas)
                    Assert(block.ActualWidth <= parent.ActualWidth + 1, $"{where}: cut on the side: {words}");
                if (block.TextTrimming == TextTrimming.None && block.TextWrapping == TextWrapping.NoWrap)
                { var free = new TextBlock { Text = words, FontSize = block.FontSize, FontWeight = block.FontWeight, FontFamily = block.FontFamily }; free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); Assert(free.DesiredSize.Width <= block.ActualWidth + 1.5, $"{where}: cut: {words}"); }
            }
            // The marks on the drawings of the phone.
            foreach (var canvas in Parts<Canvas>(overlay)) foreach (var label in canvas.Children.OfType<Border>().Where(border => border.Child is TextBlock))
            { var place = label.TransformToAncestor(canvas).TransformBounds(new Rect(label.RenderSize)); Assert(place.Left >= -1 && place.Right <= canvas.Width + 1, $"{where}: a mark leaves the drawing: {((TextBlock)label.Child).Text}"); }
        }
        foreach (bool narrow in new[] { false, true })
        {
            (width, height) = narrow ? (420, 520) : (950, 600);
            if (narrow) Call("SetCompact", true);
            Arrange();
            var button = Control<Button>(narrow ? "OtpImportCompact" : "OtpImportButton");
            for (int language = 0; language < 10; language++)
            {
                string name = (narrow ? "narrow-" : "wide-") + language;
                SetLanguage(language); Arrange();
                Assert(button.IsVisible | button.Visibility == Visibility.Visible && button.TranslatePoint(new Point(button.ActualWidth, 0), view).X <= width, name + ": the button for the import is not seen");
                if (!narrow) Assert(Control<Button>("OtpAddButton").TranslatePoint(new Point(Control<Button>("OtpAddButton").ActualWidth, 0), view).X <= width, name + ": the header does not fit");
                Click(button); Whole(name, language); Capture(name + "-1-open");
                clipPicture = Bitmap(latin); Way(4); Call("PasteIntoImport"); Read(); Whole(name + " picture", language); Capture(name + "-2-codes");
                Way(5); Whole(name + " text", language); Capture(name + "-3-text");
                Way(3); Whole(name + " library", language); Capture(name + "-4-library");
                Pretend(); Way(2); Whole(name + " installed", language); Capture(name + "-5-installed"); store.Uninstall(CameraLibrary.Microsoft);
                Way(0); Follow("look"); Whole(name + " look", language); Capture(name + "-6-look"); Click(Tagged("ok"));
                Follow("keep"); Whole(name + " keep", language); Capture(name + "-7-keep"); Click(Tagged("ok"));
                Volatile.Write(ref before, null); Click(Tagged("main")); Pump(() => Get("importPixels") is not null, "no picture"); Whole(name + " camera", language); if (!narrow) CameraFits(name); Capture(name + "-8-camera");
                leaving = Leave(); Whole(name + " question", language); Capture(name + "-9-question"); Click(Tagged("leave")); Assert(leaving.Result, "closing");
            }
            SetLanguage(0);
        }
        clipPicture = null;

        // The window becomes wider and narrower while it is open.
        Click(Control<Button>("OtpImportCompact")); Assert((bool)Get("importNarrow")! && Parts<ComboBox>(overlay).Any(), "the narrow window has no list of the ways");
        Way(5); Field().Text = "otpauth://totp/Театр%20Test:a?secret=THEATRETESTTHEAT"; Pump(() => Seen().Contains("Готово к сохранению · 1"), "a link in the narrow window");
        width = 1000; height = 600; Arrange(); Assert(!(bool)Get("importNarrow")! && !Parts<ComboBox>(overlay).Any() && Seen().Contains("Готово к сохранению · 1"), "a wider window lost the codes");

        // Closing the vault asks first; then nothing stays.
        var locking = (Task<bool>)Call("LockVault")!; Arrange(); Assert(!locking.IsCompleted && Seen().Contains("Закрыть без сохранения?"), "closing the vault does not ask"); Click(Tagged("back")); Await(locking); Assert(!locking.Result && Get("session") == vault, "the vault was closed anyway");
        locking = (Task<bool>)Call("LockVault")!; Arrange(); Click(Tagged("leave")); Await(locking);
        Assert(locking.Result && Get("session") is null && Get("importList") is null && overlay.Children.Count == 0 && notes.Children.Count == 0 && !((System.Collections.IEnumerable)Get("importLeftOut")!).Cast<object>().Any(), "closing the vault left something of the import");

        // The camera is let go while the window does nothing: closing the program waits for it on the same thread.
        Set("session", vault = VaultSession.Open(path, password)); Call("EnterWorkspace"); Call("OpenOtpSection"); Arrange(); Click(Control<Button>("OtpImportButton"));
        int started = cameras.Count; Click(Tagged("main")); Pump(() => cameras.Count > started && cameras[started].Reads > 2, "the camera is not on"); Thread.Sleep(100);
        var scanner = (CameraScanner)Get("importScanner")!; Call("CloseOtpImport"); Assert(scanner.Finished.Wait(10_000) && cameras[started].Closed == 1, "the camera waits for the window"); Await((Task<bool>)Call("LockVault")!);

        // An empty section offers the import too.
        var empty = TestVault.Create(Path.Combine(root, "demo-empty.kdbx"), password); Set("session", empty); Call("EnterWorkspace"); Call("OpenOtpSection"); Call("SetCompact", false); Arrange(); Capture("12-empty");
        Click(Control<Button>("OtpEmptyImport")); Assert(overlay.Visibility == Visibility.Visible, "the empty section does not open the import"); Await(Leave()); Await((Task)Call("LockVault")!);
        Assert(cameras.All(camera => camera.Closed == 1), "a camera stayed on");
        Set("otpNow", (Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));
        Console.WriteLine("PASS WPF: import of one-time codes (camera, picture, text, file, libraries, repeats, failed save, saving with a typed text, 10 languages, narrow window)");
    }
}
