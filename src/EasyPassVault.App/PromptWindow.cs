using System.Windows;
using System.Windows.Controls;

namespace EasyPassVault.App;

internal sealed class PromptWindow : Window
{
    private const double NarrowOwner = 600;
    private readonly PasswordBox password = new();
    private readonly PasswordBox repeat = new();
    private readonly TextBox text = new();
    private readonly MasterPasswordView? creation;
    private readonly Button cancel;
    public string Value => secret ? password.Password : text.Text;
    /// <summary>What the field had before the user typed; closing the vault by time keeps only what was typed.</summary>
    public string Untouched { get; init; } = "";
    private readonly bool secret;

    /// <param name="confirm">A new master password: typed twice, with what is thought of it.</param>
    /// <param name="words">Needed with <paramref name="confirm"/>.</param>
    /// <param name="explain">Opens the explanation over this window; gets the question that was pressed.</param>
    public PromptWindow(Window owner, string title, string label, Func<string, string> T, bool isSecret, bool confirm = false, string initial = "", PasswordWords? words = null, Action<string, Window>? explain = null)
    {
        UiFonts.Follow(this);
        Themes.Follow(this);
        Owner = owner; Title = title; secret = isSecret;
        Width = 450; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        text.Text = initial;
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        cancel = new Button { Content = T("Отмена"), IsCancel = true };
        var ok = new Button { Content = confirm ? T("Создать") : T("Продолжить"), IsDefault = true };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        if (confirm)
        {
            if (owner is not { ActualWidth: > 0 and < NarrowOwner }) Width = 888;
            creation = new(words!, password, repeat);
            creation.Asked += question => explain?.Invoke(question, this);
            void Compare()
            {
                creation.Say(creation.MayBecomeSame ? "" : T("Пароли не совпадают."));
                ok.IsEnabled = !creation.IsEmpty && creation.IsSame;
            }
            creation.Changed += Compare;
            Compare();
            ok.Style = (Style)FindResource("Primary");
            panel.Children.Add(creation);
            // On a low screen the fields scroll and the buttons stay in sight.
            MaxHeight = SystemParameters.WorkArea.Height;
            panel.Margin = new Thickness(24, 18, 24, 0);
            buttons.Margin = new Thickness(24, 12, 21, 18);
            var page = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            page.Children.Add(buttons);
            page.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = page;
        }
        else
        {
            panel.Children.Add(secret ? password : text);
            panel.Children.Add(error); panel.Children.Add(buttons);
            Content = panel;
        }
        ok.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(Value)) DialogResult = true;
            else if (creation is not null) creation.Say(T("Поле не может быть пустым."));
            else error.Text = T("Поле не может быть пустым.");
        };
        Loaded += (_, _) => { if (creation is not null) creation.FocusFirst(); else if (secret) password.Focus(); else { text.Focus(); text.SelectAll(); } };
    }

    /// <summary>"Back" stands in the place of "Cancel": the window before this one comes again. Esc does the same, the cross gives up everything.</summary>
    public void OfferBack(string text) { cancel.Content = text; cancel.Click += (_, _) => WentBack = true; }
    public bool WentBack { get; private set; }
    /// <summary>The password that was typed before the vault could not be made.</summary>
    public void Put(string typed) { password.Password = typed; repeat.Password = typed; }

    /// <summary>A password is typed here.</summary>
    public bool HasSecret => secret && password.SecurePassword.Length + repeat.SecurePassword.Length > 0;
    public void Clear() { password.Clear(); repeat.Clear(); text.Clear(); creation?.Hide(); }
}
