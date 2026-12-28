using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>What a separate group of checks needs of the program's window: its fields, methods and controls, and pictures without a screen.</summary>
internal sealed class Ui(Window window, FrameworkElement view, string root, string password, Func<string, RenderTargetBitmap> capture)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    /// <summary>
    /// A search in former versions that takes longer than 15 ms adds its rows later. On a busy computer that may be any search, so the
    /// checks wait for it after every change of the query; those of the waiting itself turn this off.
    /// </summary>
    public static bool WaitsForSearch = true;
    public string Root => root;
    public string Password => password;
    public FrameworkElement View => view;
    public Window Window => window;

    public object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
    public object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    public void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    public T Control<T>(string name) => (T)window.FindName(name);
    public VaultSession Session => (VaultSession)Get("session")!;
    public VaultItem? Draft => (VaultItem?)Get("draft");
    public WindowLayout Layout { get => (WindowLayout)Get("layout")!; set => Set("layout", value); }
    public string Status => Control<TextBlock>("Status").Text;

    public void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    public void Click(UIElement button)
    {
        Assert(button.IsEnabled, "The button is off: " + (button as ContentControl)?.Content);
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }
    public void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    public void Shot(string name) { Settle(); capture(name); }
    /// <summary>A picture of the window's own size, for example the smallest one.</summary>
    public void Shot(string name, double width, double height)
    {
        Settle();
        view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout();
        Settle(); view.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
    }
    /// <summary>The words that are really drawn, with those made from templates.</summary>
    public static string Drawn(DependencyObject parent)
    {
        var words = new List<string>();
        void Walk(DependencyObject at)
        {
            if (at is UIElement { Visibility: not Visibility.Visible }) return;
            if (at is TextBlock block) words.Add(new TextRange(block.ContentStart, block.ContentEnd).Text.Replace("\u200E", ""));
            for (int n = 0; n < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); n++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(at, n));
        }
        Walk(parent);
        return string.Join("|", words);
    }

    public static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Inside<T>(child)) yield return nested;
        }
    }
    public static string Words(DependencyObject parent) => string.Join("|", Inside<TextBlock>(parent).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text.Replace("\u200E", "")));
    public static Button Button(DependencyObject parent, string text) => Inside<Button>(parent).Single(button => button.Content is string content ? content == text : button.Content is TextBlock block && block.Text == text);

    public void Await(Task task)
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

    public static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    public VaultSession Create(string name) => TestVault.Create(Path.Combine(root, name), password);
    public void Open(VaultSession vault) { Set("session", vault); Call("EnterWorkspace"); }
    public void Save() { var task = (Task<bool>)Call("SaveChanges", [null])!; Await(task); Assert(task.Result, "Not saved: " + Status); }
    public void Close() { Call("ClearPending"); Await((Task)Call("LockVault")!); }
}
