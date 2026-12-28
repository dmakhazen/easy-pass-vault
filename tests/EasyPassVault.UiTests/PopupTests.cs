using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// What is not in the main window: menus, tooltips and the separate windows, in Arabic and in a dark theme. They are laid out without
/// opening them, nothing appears on the screen. Everything in the vault is made up.
/// </summary>
internal sealed class PopupTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("Popups: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private T Control<T>(string name) => (T)window.FindName(name);
    private static SolidColorBrush Paint(string name) => (SolidColorBrush)Application.Current.GetType().Assembly.GetType("EasyPassVault.App.Paint")!.GetField(name)!.GetValue(null)!;
    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    private static string NewId() => Convert.ToHexString(Guid.NewGuid().ToByteArray());
    private static bool IsArabic(string text) => text.Any(letter => letter is >= '\u0600' and <= '\u06FF');

    private string where = "";
    private int looked;

    public void Run()
    {
        var before = Get("layout");
        string path = Path.Combine(root, "demo-vault.kdbx"), mail = NewId(), file = NewId();
        using (var made = TestVault.Create(path, password))
        {
            var entry = new VaultItem(mail, made.Folders[1].Id, ItemKind.Login, "Example", "demo@example.com", "Demo-mail-1", "https://example.com", "note") { Attachments = [new("scan.txt", AttachmentContent.FromBytes("demo"u8.ToArray()), DateTime.UtcNow)] };
            made.SaveItems([entry, new(file, made.Folders[2].Id, ItemKind.Text, "network.txt", Text: "# Example\nRouter: demo-router")]);
            made.SaveItem(entry with { Login = "second@example.com" });
        }
        Set("layout", new WindowLayout { KeepPastFiles = false, VersionInFileName = false }); Set("session", VaultSession.Open(path, password)); Call("EnterWorkspace");
        foreach (var (language, name, theme) in new[] { (5, "ar", ThemeNames.Default), (5, "ar", "nord"), (0, "ru", "nord"), (0, "ru", "latte") })
        {
            where = $"{name}-{theme}"; ThemeAudit.Apply(theme); Call("SetLanguage", language); Call("ShowItem", mail); LayMain();
            Call("UpdateTextMenu"); // As at the opening of the menu.
            foreach (string menu in new[] { "MainMenu", "FolderMenu", "TextMenu", "OtpMenu" }) Picture("menu-" + menu, Control<ContextMenu>(menu), double.PositiveInfinity);
            Tooltips();
            Windows();
        }
        ThemeAudit.Apply(null); Call("SetLanguage", 0); Call("LockVault"); Set("layout", before);
        Assert(looked > 200, "too few texts were looked at: " + looked);
        Console.WriteLine($"PASS popups: menus, tooltips and separate windows, {looked} texts in Arabic and in dark themes");
    }

    private void LayMain() { for (int pass = 0; pass < 2; pass++) { Idle(); view.Measure(new Size(1164, 721)); view.Arrange(new Rect(0, 0, 1164, 721)); view.UpdateLayout(); } }

    /// <summary>All tooltips of the open screens, each made as WPF makes it from a text, in one picture.</summary>
    private void Tooltips()
    {
        var texts = new List<string>();
        void Collect() { LayMain(); texts.AddRange(Visuals(view).OfType<FrameworkElement>().Select(element => element.ToolTip).OfType<string>()); }
        Collect();
        Call("SettingsClick", window, new RoutedEventArgs()); Collect(); Call("CloseSettings");
        Call("HistoryClick", window, new RoutedEventArgs()); Collect(); Call("CloseHistory");
        Call("SelectFolder", "otp"); Collect(); Call("SelectFolder", "");
        var tips = new WrapPanel { Width = 1000, Background = Paint("Panel") };
        foreach (string text in texts.Where(text => text.Trim().Length > 0).Distinct()) tips.Children.Add(new Border { Margin = new Thickness(6), Child = new ToolTipFace(text) });
        Assert(tips.Children.Count > 15, "few tooltips: " + tips.Children.Count);
        Picture("tooltips", tips, 1000);
    }

    /// <summary>A tooltip is a window of its own and cannot be put into a panel, so its picture is taken.</summary>
    private sealed class ToolTipFace : Image
    {
        public ToolTip Tip { get; }
        public ToolTipFace(string text)
        {
            Tip = new ToolTip { Content = text };
            for (int pass = 0; pass < 2; pass++) { Tip.Measure(new Size(500, double.PositiveInfinity)); Tip.Arrange(new Rect(Tip.DesiredSize)); Tip.UpdateLayout(); }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(Tip.ActualWidth), (int)Math.Ceiling(Tip.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(Tip);
            Source = bitmap; Stretch = Stretch.None;
        }
    }

    private void Windows()
    {
        var assembly = window.GetType().Assembly;
        Func<string, string> T = text => (string)window.GetType().GetMethod("T", Hidden, [typeof(string)])!.Invoke(window, [text])!;
        Window Make(string type, params object?[] args) => (Window)assembly.GetType("EasyPassVault.App." + type)!.GetConstructors(Hidden).Single(constructor => constructor.GetParameters().Length == args.Length).Invoke(args);
        Own("generator", (Window)Call("CreateGeneratorWindow")!, 444);
        Own("versions", (Window)Call("CreateVersionsWindow", Get("session"))!, 760);
        Own("confirm", Make("ConfirmWindow", T("Удалить вложение"), T("Удалить вложение «{0}»?").Replace("{0}", "scan.txt"), T("Удалить"), T, null), 444);
        Own("confirm-large", Make("ConfirmWindow", T("Просмотр"), T("Вложение больше 20 МБ ({0}). Просмотр может открываться медленно. Открыть?").Replace("{0}", "25"), T("Открыть"), T, null), 444);
        var preview = TextPreview.Build(Encoding.UTF8.GetBytes("{ \"name\": \"demo\", }"), json: true);
        Own("preview", (Window)Call("CreateTextPreview", "demo.json", preview)!, 744);
        // The window that asks for a password has an owner, which must have been shown; here it is made without one.
        Own("prompt", Prompt(assembly, T), 872);
    }

    private Window Prompt(Assembly assembly, Func<string, string> T)
    {
        var constructor = assembly.GetType("EasyPassVault.App.PromptWindow")!.GetConstructors().Single();
        return (Window)constructor.Invoke([null, T("Создать хранилище"), T("Главный пароль"), T, true, true, "", Call("get_PasswordWords"), null]);
    }

    private void Own(string name, Window own, double width)
    {
        bool usual = where.EndsWith(ThemeNames.Default, StringComparison.Ordinal);
        if (!usual) Assert(own.Foreground is SolidColorBrush ink && own.Background is SolidColorBrush back && ThemeAudit.Contrast(ink.Color, back.Color) >= 4.5, $"{where}: the letters of the window “{name}” cannot be read: {own.Foreground} on {own.Background}");
        var content = (FrameworkElement)own.Content; own.Content = null;
        var frame = new Border { Child = content, Background = own.Background is SolidColorBrush { Color.A: 255 } ? own.Background : Brushes.White };
        frame.Resources.MergedDictionaries.Add(own.Resources); // The generator has colours of its own for its check boxes.
        TextElement.SetForeground(frame, own.Foreground); TextElement.SetFontFamily(frame, own.FontFamily); TextElement.SetFontSize(frame, own.FontSize);
        Picture("window-" + name, frame, width);
        own.Close();
    }

    private void Picture(string name, FrameworkElement element, double width)
    {
        for (int pass = 0; pass < 3; pass++) { element.Measure(new Size(width, 700)); element.Arrange(new Rect(0, 0, double.IsInfinity(width) ? element.DesiredSize.Width : width, element.DesiredSize.Height)); element.UpdateLayout(); Idle(); }
        foreach (var block in Visuals(element).SelectMany(visual => visual is ToolTipFace face ? Visuals(face.Tip) : [visual]).OfType<TextBlock>().Where(block => block.ActualWidth > 0 && block.Text.Length > 0))
        {
            looked++;
            bool turned = block.FlowDirection == FlowDirection.RightToLeft;
            Assert(turned == IsArabic(block.Text), $"{where}, {name}: the direction of “{block.Text}”: {block.FlowDirection}");
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(element.ActualWidth)), Math.Max(1, (int)Math.Ceiling(element.ActualHeight)), 96, 96, PixelFormats.Pbgra32); bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(root, $"{where}-{name}.png")); encoder.Save(file);
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject parent)
    {
        if (parent is UIElement { Visibility: not Visibility.Visible }) yield break;
        yield return parent;
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(parent); n++) foreach (var visual in Visuals(VisualTreeHelper.GetChild(parent, n))) yield return visual;
    }
}
