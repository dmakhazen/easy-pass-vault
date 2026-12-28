using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// The main screens in every language, wide and narrow: pictures and a list of texts that are cut, shortened or run into each other
/// (l10n.txt). Run with "--only l10n"; EPV_LANGUAGES=ar,hi takes only some of them. Everything in the vault is made up.
/// </summary>
internal static class L10nTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    public static void Run(Window window, FrameworkElement view, string root, string password)
    {
        object? Call(string name, params object?[] args) => window.GetType().GetMethods(Hidden).First(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(window, args);
        object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
        T Control<T>(string name) => (T)window.FindName(name);
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Languages: " + message); }
        void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        void Await(Task task) { for (var watch = System.Diagnostics.Stopwatch.StartNew(); !task.IsCompleted && watch.Elapsed.TotalSeconds < 60; Thread.Sleep(5)) Idle(); task.GetAwaiter().GetResult(); }
        string[] names = ["ru", "en", "zh", "hi", "es", "ar", "fr", "bn", "pt", "id"];
        var found = new List<string>(); int language = 0; bool narrow = false;
        var problems = typeof(FontFit).GetMethod("Problems", BindingFlags.NonPublic | BindingFlags.Static)!;
        void Look(string screen)
        {
            int width = narrow ? 444 : 1164;
            for (int i = 0; i < 2; i++) { view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); Idle(); }
            foreach (string problem in ((IEnumerable<string>)problems.Invoke(null, [view, FontNames.Default])!).Where(problem => !problem.StartsWith("another font", StringComparison.Ordinal) && !problem.StartsWith("made-up", StringComparison.Ordinal)))
                found.Add($"{names[language]}\t{(narrow ? "narrow" : "wide")}\t{screen}\t{problem}");
            var bitmap = new RenderTargetBitmap(width, 721, 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual(); using (var draw = back.RenderOpen()) draw.DrawRectangle(window.Background, null, new Rect(0, 0, width, 721));
            bitmap.Render(back); bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, $"{screen}-{(narrow ? "narrow" : "wide")}-{names[language]}.png")); encoder.Save(file);
        }
        void Each(string screen, Action show, Action hide)
        {
            foreach (bool small in new[] { false, true })
                foreach (int index in Environment.GetEnvironmentVariable("EPV_LANGUAGES") is { Length: > 0 } some ? some.Split(',').Select(name => Array.IndexOf(names, name)).ToArray() : Enumerable.Range(0, names.Length).ToArray())
                {
                    narrow = small; language = index;
                    if ((bool)Get("compact")! != small) Call("SetCompact", small);
                    Call("SetLanguage", index); show(); Look(screen); hide();
                }
            Call("SetLanguage", 0); Call("SetCompact", false); narrow = false; language = 0;
        }

        string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string path = Path.Combine(root, "Demo.kdbx"), mail = NewId(), file = NewId();
        using (var made = TestVault.Create(path, password))
            made.SaveChanges(new() { Items = [new(mail, made.Folders[1].Id, ItemKind.Login, "Example", "demo@example.com", "Demo-mail-1", "https://example.com", Text: "note"), new(file, made.Folders[2].Id, ItemKind.Text, "network.txt", Text: "# Example\nRouter: demo-router")] });
        Set("layout", new WindowLayout()); Set("session", VaultSession.Open(path, password)); Call("EnterWorkspace");
        foreach (string login in new[] { "second@example.com", "third@example.com", "fourth@example.com" })
        {
            Call("ShowItem", mail); Look("prepare"); Control<TextBox>("LoginField").Text = login;
            var save = (Task<bool>)Call("SaveChanges", new object?[] { null })!; Await(save); Assert(save.Result, "the vault was not saved"); path = ((VaultSession)Get("session")!).FilePath;
        }
        found.Clear();
        Each("entry", () => Call("ShowItem", mail), () => { });
        Each("text", () => Call("ShowItem", file), () => { });
        Each("edited", () => { Call("ShowItem", mail); Control<TextBox>("LoginField").Text = "edited@example.com"; }, () => Call("ClearPending"));
        Each("settings", () => Call("SettingsClick", window, new RoutedEventArgs()), () => Call("CloseSettings"));
        Each("history", () => { Call("ShowItem", mail); Call("HistoryClick", window, new RoutedEventArgs()); }, () => Call("CloseHistory"));
        Await((Task)Call("LockVault")!);
        Each("start", () => { }, () => { });
        // The main file is damaged, the previous copies are whole.
        byte[] bytes = File.ReadAllBytes(path); for (int i = bytes.Length / 2; i < bytes.Length / 2 + 64; i++) bytes[i] ^= 0x5A; File.WriteAllBytes(path, bytes);
        Control<PasswordBox>("RecentPassword").Password = password; Await((Task)Call("OpenRecent")!);
        Assert(Control<FrameworkElement>("DamagedPane").Visibility == Visibility.Visible, "the damaged file is not shown");
        Each("damaged", () => { }, () => { });
        Call("CloseDamaged", new object?[] { null });
        File.WriteAllLines(Path.Combine(root, "l10n.txt"), found);
        Console.WriteLine($"PASS WPF: main screens in {names.Length} languages; texts that do not fit: {found.Count(line => !line.StartsWith("ru"))}, see {Path.Combine(root, "l10n.txt")}");
    }
}
