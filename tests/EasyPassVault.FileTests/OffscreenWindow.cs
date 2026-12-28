using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.FileTests;

/// <summary>The real window of the program, never shown: its own code opens, edits and saves the files. One for the process, on a thread of its own.</summary>
internal sealed class OffscreenWindow
{
    private readonly Window window;
    public FrameworkElement View { get; }
    public List<string> Errors { get; } = [];

    private OffscreenWindow(string folder)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var assembly = Assembly.LoadFrom(Path.GetFullPath("src/EasyPassVault.App/bin/Debug/net10.0-windows/win-x64/easy-pass-vault.dll"));
        NoWindow.Start(assembly);
        window = (Window)Activator.CreateInstance(assembly.GetType("EasyPassVault.App.MainWindow")!)!;
        Call("SetLanguage", 0); // Without a settings file the program starts in English.
        Idle();
        NoWindow.Check();
        View = (FrameworkElement)window.Content;
        window.Content = null;
        View.Resources.MergedDictionaries.Add(window.Resources);
        // Settings go to the test folder; an error is collected, a window would wait for somebody at the screen.
        Set("layoutPath", Path.Combine(folder, WindowLayout.FileName));
        Set("layout", new WindowLayout());
        Set("reportError", (Action<string>)Errors.Add);
        Set("askYesNo", (Func<string, string, bool>)((message, _) => throw new Exception("A question nobody answers: " + message)));
        Lay();
    }

    /// <summary>Runs the action with the window; an exception comes back to the caller.</summary>
    public static void Use(string folder, Action<OffscreenWindow> action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(new OffscreenWindow(folder)); } catch (Exception ex) { failure = ex; } finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (failure is not null) throw new Exception("In the window: " + (failure is TargetInvocationException { InnerException: { } inner } ? inner : failure), failure);
    }

    private const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    public T Control<T>(string name) => (T)window.FindName(name);
    public object? Get(string field) => window.GetType().GetField(field, All)!.GetValue(window);
    public void Set(string field, object? value) => window.GetType().GetField(field, All)!.SetValue(window, value);
    public object? Call(string method, params object?[] args) => window.GetType().GetMethod(method, All)!.Invoke(window, args);
    public bool Has(string method) => window.GetType().GetMethod(method, All, []) is not null;
    public VaultSession Session => (VaultSession)Get("session")!;
    public VaultItem? Draft => (VaultItem?)Get("draft");
    public void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    public void Lay() { View.Measure(new Size(1164, 721)); View.Arrange(new Rect(0, 0, 1164, 721)); View.UpdateLayout(); }

    /// <summary>Draws the window into a file, only with "--pictures folder". Nothing appears on the desktop.</summary>
    public void Picture(string name)
    {
        if (Run.Pictures is null) return;
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); Lay();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1164, 721, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); bitmap.Render(View);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Run.Pictures, name + ".png")); encoder.Save(file);
    }

    public bool Await(object? task)
    {
        var running = (Task<bool>)task!;
        if (!running.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var dispatcher = Dispatcher.CurrentDispatcher;
            running.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        return running.GetAwaiter().GetResult();
    }

    public bool Open(string file, string password) => Await(Call("OpenVault", file, password));
    public bool Save() => Await(Call("SaveChanges", [null]));
    /// <summary>What the line at the bottom says one after another meanwhile. A copy on another disk follows a save and tells its own news.</summary>
    public List<string> StatusesOf(Action action)
    {
        var status = Control<TextBlock>("Status"); var said = new List<string>();
        var text = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)); void Changed(object? sender, EventArgs e) => said.Add(status.Text);
        text.AddValueChanged(status, Changed);
        try { action(); } finally { text.RemoveValueChanged(status, Changed); }
        return said;
    }
    public void Close() => Await(Call("LockVault"));
    public void Type(string field, string text) => Control<TextBox>(field).Text = text;
}
