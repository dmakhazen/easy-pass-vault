using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// How the window "Import codes" looks. The three columns are the ways on the left, the chosen way in the middle and the codes
// on the right; in a narrow window they go one under another. The parts are built again when something in them changes.
public partial class MainWindow
{
    private const int NarrowImport = 760;
    private static readonly Uri ExtractPage = new("https://github.com/scito/extract_otp_secrets"), LinkFormatPage = new("https://github.com/google/google-authenticator/wiki/Key-Uri-Format"),
        MicrosoftLicense = new("https://aka.ms/WinSDKLicenseURL"), OpenCvLicense = new("https://github.com/opencv/opencv/blob/4.14.0/LICENSE");
    private const string ImportSample = "\n\nName:    demo@example.com\nSecret:  DEMODEMODEMODEMO\nIssuer:  {0}\nType:    totp";
    private static readonly Brush ErrorInk = Paint.BadInk, PaleInk = Paint.TextPale, ImportShade = Paint.ShadeInner;

    private bool importNarrow;
    private Border? importBox;
    private Panel? importWays, importCentre, importCodes;
    private Decorator? importFooter;
    private Grid? importPage, importLayer;
    private Image? importPicture;
    private WriteableBitmap? importPixels;
    private TextBlock? importMessage;
    private Grid? importBar;

    private bool ImportDialogOpen => importLayer?.Visibility == Visibility.Visible;

    private void BuildImport()
    {
        ClearImportView();
        double width = Root.ActualWidth;
        importNarrow = width - 32 < NarrowImport;
        if (OtpImportOverlay.Resources.Count == 0)
            foreach (string key in new[] { "", "PointerOver", "Pressed" }) // Otherwise the colour comes from the settings of Windows.
                OtpImportOverlay.Resources["CheckBoxCheckBackgroundFillChecked" + key] = OtpImportOverlay.Resources["CheckBoxCheckBackgroundStrokeChecked" + key] = FindResource("Green");

        var close = new Button { Tag = "close", Content = "×", Style = (Style)FindResource("Mini"), Width = 31, Height = 31, Padding = new Thickness(0), FontSize = 17, ToolTip = T("Закрыть") };
        AutomationProperties.SetName(close, T("Закрыть"));
        close.Click += (_, _) => _ = LeaveOtpImport();
        DockPanel.SetDock(close, Dock.Right);
        var head = new DockPanel();
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = T("Импорт кодов"), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        importWays = new StackPanel();
        importCentre = new Grid();
        importCodes = new StackPanel();
        importFooter = new Border { BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 11, 14, 11), Background = Paint.ListBack };

        importPage = new Grid();
        importPage.RowDefinitions.Add(new() { Height = new GridLength(44) });
        importPage.RowDefinitions.Add(new());
        importPage.Children.Add(new Border { Child = head, Background = Paint.PanelHead, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(10, 10, 0, 0), Padding = new Thickness(18, 0, 8, 0) });
        Panel body = importNarrow ? NarrowBody() : WideBody();
        Grid.SetRow(body, 1);
        importPage.Children.Add(body);

        importLayer = new Grid { Visibility = Visibility.Collapsed };
        KeyboardNavigation.SetTabNavigation(importLayer, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(importLayer, KeyboardNavigationMode.Cycle);
        var inside = new Grid();
        inside.Children.Add(importPage);
        inside.Children.Add(importLayer);
        importBox = new Border
        {
            Child = inside, MaxWidth = 940, MaxHeight = importNarrow ? double.PositiveInfinity : 540, Margin = new Thickness(importNarrow ? 8 : 16), Background = Paint.Popup, CornerRadius = new CornerRadius(10),
            Effect = Marks.Shadow(40, 16, 0.35)
        };
        AutomationProperties.SetName(importBox, T("Импорт кодов"));
        OtpImportOverlay.Children.Add(importBox);
        BuildImportWays();
        BuildImportCentre();
        BuildImportCodes();
    }

    private Grid WideBody()
    {
        var grid = new Grid();
        foreach (var width in new[] { new GridLength(226), new GridLength(1, GridUnitType.Star), new GridLength(256) }) grid.ColumnDefinitions.Add(new() { Width = width });
        var ways = new Border { Background = Paint.PanelLow, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 1, 0), CornerRadius = new CornerRadius(0, 0, 0, 10), Child = Scroll(importWays!, new Thickness(8, 10, 8, 10)) };
        var codes = new DockPanel { Background = Paint.ListBack };
        DockPanel.SetDock(importFooter!, Dock.Bottom);
        ((Border)importFooter!).CornerRadius = new CornerRadius(0, 0, 10, 0);
        codes.Children.Add(importFooter!);
        codes.Children.Add(Scroll(importCodes!, new Thickness(0, 13, 0, 8)));
        var right = new Border { BorderBrush = LineBrush, BorderThickness = new Thickness(1, 0, 0, 0), Child = codes };
        // The middle fills the height, and what does not fit is scrolled.
        var centre = Scroll(importCentre!, new Thickness(18, 14, 18, 14));
        importCentre!.SetBinding(MinHeightProperty, new System.Windows.Data.Binding(nameof(ScrollViewer.ViewportHeight)) { Source = centre, Converter = new Less(28) });
        Grid.SetColumn(centre, 1); Grid.SetColumn(right, 2);
        grid.Children.Add(ways); grid.Children.Add(centre); grid.Children.Add(right);
        return grid;
    }

    private DockPanel NarrowBody()
    {
        var parts = new StackPanel();
        importWays!.Margin = new Thickness(0, 0, 0, 12);
        parts.Children.Add(importWays);
        parts.Children.Add(importCentre!);
        parts.Children.Add(new Border { Child = importCodes, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(-14, 14, -14, 0), Padding = new Thickness(0, 10, 0, 0) });
        var body = new DockPanel();
        DockPanel.SetDock(importFooter!, Dock.Bottom);
        ((Border)importFooter!).CornerRadius = new CornerRadius(0, 0, 10, 10);
        body.Children.Add(importFooter!);
        body.Children.Add(Scroll(parts, new Thickness(14, 12, 14, 12)));
        return body;
    }

    private static ScrollViewer Scroll(FrameworkElement content, Thickness margin)
    {
        content.Margin = margin;
        return new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    /// <summary>The height of the visible part without the margins.</summary>
    private sealed class Less(double by) : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Math.Max(0, (double)value - by);
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    private void ClearImportView()
    {
        ClearCameraFrame();
        OtpImportOverlay.Children.Clear();
        importBox = null; importWays = importCentre = importCodes = null; importFooter = null; importPage = importLayer = null;
        importPicture = null; importMessage = null; importBar = null;
    }

    /// <summary>After a change of the size of the window.</summary>
    private void PlaceImport()
    {
        if (ImportOpen && importNarrow != Root.ActualWidth - 32 < NarrowImport) RefreshImport();
    }

    /// <summary>Also after a change of the language. A question or a hint that is open is closed.</summary>
    private void RefreshImport()
    {
        if (!ImportOpen) return;
        LeaveImportWith(false);
        BuildImport();
        FocusImport("close");
    }

    private void FocusImport(string tag)
    {
        if (Find(OtpImportOverlay) is { } element) element.Focus();
        IInputElement? Find(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is FrameworkElement { Focusable: true, IsEnabled: true } element && Equals(element.Tag, tag)) return element;
                if (child is Hyperlink link && Equals(link.Tag, tag)) return link;
                if (Find(child) is { } found) return found;
            }
            return null;
        }
    }

    // ----- The ways -----

    private static readonly (ImportWay Way, string Name)[] WayNames =
    [
        (ImportWay.Camera, "Камера"), (ImportWay.SecondCamera, "Камера, второй способ"), (ImportWay.MicrosoftCamera, "Камера, Microsoft"), (ImportWay.OpenCvCamera, "Камера, OpenCV"),
        (ImportWay.Picture, "Картинка с QR-кодом"), (ImportWay.Text, "Текст или файл")
    ];

    private string WayHint(ImportWay way) => LibraryOf(way) is not { } library ? T("Встроено")
        : cameraLibraries.IsInstalled(library) ? Megabytes("Скачано, на диске {0} МБ", library.DiskMegabytes) : Megabytes("Скачать {0} МБ", library.DownloadMegabytes);

    private string Megabytes(string text, int size) => T(text).Replace("{0}", size.ToString(UiCulture));
    private string LibraryName(CameraLibrary library) => T(library == CameraLibrary.Microsoft ? "библиотеку Microsoft" : "библиотеку OpenCV");

    private void BuildImportWays()
    {
        if (importWays is null) return;
        bool focused = importWays.IsKeyboardFocusWithin;
        importWays.Children.Clear();
        if (importNarrow)
        {
            var box = new ComboBox { Tag = "way", SelectedIndex = (int)importWay, HorizontalAlignment = HorizontalAlignment.Stretch };
            // Beside the arrow there is little room for a wide font.
            var words = new FrameworkElementFactory(typeof(TextBlock));
            words.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
            words.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            var fit = new FrameworkElementFactory(typeof(FitText));
            fit.AppendChild(words);
            box.ItemTemplate = new DataTemplate { VisualTree = fit };
            foreach (var (way, name) in WayNames) box.Items.Add(T(name) + " · " + WayHint(way));
            box.SelectedIndex = (int)importWay;
            AutomationProperties.SetName(box, T("Импорт кодов"));
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) Dispatcher.BeginInvoke(() => ChooseImportWay((ImportWay)box.SelectedIndex)); };
            importWays.Children.Add(box);
        }
        else
            foreach (var (way, name) in WayNames)
            {
                if (way is ImportWay.Camera or ImportWay.Picture)
                    importWays.Children.Add(new TextBlock { Text = T(way == ImportWay.Camera ? "С камерой" : "Без камеры"), FontSize = 12, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, way == ImportWay.Camera ? 0 : 8, 8, 4) });
                var words = new StackPanel();
                words.Children.Add(new TextBlock { Text = T(name), FontWeight = way == importWay ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap });
                words.Children.Add(new TextBlock { Text = WayHint(way), FontSize = 12, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap });
                var button = new Button { Style = (Style)FindResource("FolderRow"), Content = words, Tag = way == importWay ? "Selected" : null, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 2) };
                AutomationProperties.SetName(button, T(name) + ". " + WayHint(way));
                AutomationProperties.SetItemStatus(button, way == importWay ? T("Выбрать") : "");
                button.Click += (_, _) => ChooseImportWay(way);
                importWays.Children.Add(button);
                if (focused && way == importWay) button.Focus();
            }
        if (focused && importNarrow) importWays.Children[0].Focus();
    }

    // ----- The middle -----

    private void BuildImportCentre()
    {
        if (importCentre is null) return;
        string? focused = importCentre.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.Tag as string ?? "main" : null;
        importCentre.Children.Clear();
        importPicture = null; importMessage = null; importBar = null;
        var page = new DockPanel();
        void Top(FrameworkElement part) { DockPanel.SetDock(part, Dock.Top); page.Children.Add(part); }
        void Bottom(FrameworkElement part) { DockPanel.SetDock(part, Dock.Bottom); page.Children.Add(part); }

        Top(new TextBlock { Text = T(WayNames[(int)importWay].Name), FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
        var about = new TextBlock { Foreground = QuietInk, TextWrapping = TextWrapping.Wrap };
        Fill(about, importWay switch
        {
            ImportWay.Camera => "Программа прочитает QR-код с экрана телефона.",
            ImportWay.SecondCamera => "Если в первом способе камера не включилась.",
            ImportWay.MicrosoftCamera => "Если в первых двух способах камера не включилась.",
            ImportWay.OpenCvCamera => "Если камера работает, но QR-код не читается.",
            ImportWay.Picture => "Снимок экрана или файл с QR-кодом.",
            _ => "Текст или файл otp.json из программы {0}, а также ссылки {1}"
        }, SiteLink("extract_otp_secrets", ExtractPage), SiteLink("otpauth://", LinkFormatPage));
        Top(about);

        var row = new WrapPanel { Margin = new Thickness(0, 10, -8, -8) };
        void Add(FrameworkElement part) { part.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(part); }
        var library = LibraryOf(importWay);
        FrameworkElement? middle = null;
        if (importWay == ImportWay.Text)
        {
            middle = TextPlace();
            Add(ImportButton("file", T("Выбрать файл"), false, ChooseImportFile));
        }
        else if (importWay == ImportWay.Picture)
        {
            Top(Steps(Step("Сделайте снимок QR-кода: Win+Shift+S."), Step("Вставьте снимок сюда: Ctrl+V. Или нажмите «Выбрать картинку…».")));
            middle = PicturePlace();
            Add(ImportButton("picture", T("Выбрать картинку"), false, ChooseImportPicture));
        }
        else if (library is not null && !cameraLibraries.IsInstalled(library))
        {
            var get = new TextBlock { TextWrapping = TextWrapping.Wrap };
            Fill(get, T("Скачайте {0} с сайта {1}. На диске нужно {2} МБ.").Replace("{0}", LibraryName(library)).Replace("{2}", library.DiskMegabytes.ToString(UiCulture)).Replace("{1}", "{0}"), SiteLink("nuget.org", library.Page));
            Top(Steps(get, Step("Включите камеру и покажите QR-код с телефона."),
                new TextBlock { Text = T("После импорта программа сама удалит {0}. Или удалите сами: под камерой будет кнопка «Удалить {0}».").Replace("{0}", LibraryName(library)), TextWrapping = TextWrapping.Wrap }));
            if (importDownload is null) Add(ImportButton("main", Megabytes("Скачать {0} МБ", library.DownloadMegabytes), true, () => _ = DownloadLibrary(library)));
            else
            {
                Top(new TextBlock { Text = Megabytes("Скачивается: {0} МБ", library.DownloadMegabytes) });
                importBar = new Grid { Height = 8, Background = Paint.ImportTrack, Margin = new Thickness(0, 7, 0, 0) };
                importBar.ColumnDefinitions.Add(new()); importBar.ColumnDefinitions.Add(new());
                importBar.Children.Add(new Rectangle { Fill = (Brush)FindResource("Green") });
                ShowDownloaded(importDownloaded);
                Top(importBar);
                Add(ImportButton("main", T("Отмена"), false, () => importDownload?.Cancel()));
            }
            // What is downloaded has terms of its own; those of Microsoft have to be accepted, so they can be read before the button is pressed.
            var license = library == CameraLibrary.Microsoft ? MicrosoftLicense : OpenCvLicense;
            Add(new TextBlock(MakeLink("license", T("Лицензия"), () => OpenSite(license), license.AbsoluteUri)) { VerticalAlignment = VerticalAlignment.Center });
            row.Margin = new Thickness(0, 12, -8, 0);
        }
        else
        {
            var show = Step("Выберите аккаунты, нажмите здесь «Включить камеру» и покажите QR-код.");
            show.Inlines.Add(" "); show.Inlines.Add(HintLink("look", "Как выглядит", () => ShowPhoneHint(keep: false)));
            var keep = new TextBlock { TextWrapping = TextWrapping.Wrap };
            keep.Inlines.Add(new InlineUIContainer(new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(9), Background = Paint.WarnBadge, Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock { Text = "!", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Paint.OnWarnBadge, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }) { BaselineAlignment = BaselineAlignment.Center });
            keep.Inlines.Add(new Run(T("В конце не удалите коды с телефона.") + " ") { Foreground = WarningBrush });
            keep.Inlines.Add(HintLink("keep", "Что выбрать", () => ShowPhoneHint(keep: true)));
            Top(Steps(Step("На телефоне откройте Google Authenticator."), Step("Откройте меню и нажмите «Перенести аккаунты», потом «Экспорт аккаунтов»."), show, keep));
            middle = CameraPlace();
            bool on = importCamera is ImportCamera.On or ImportCamera.Read;
            Add(on ? ImportButton("main", T("Выключить камеру"), false, () => { StopCamera(); BuildImportCentre(); BuildImportCodes(); })
                : ImportButton("main", T(importCamera == ImportCamera.Done ? "Прочитать ещё QR-код" : "Включить камеру"), importCamera != ImportCamera.Done, StartCamera));
            if (library is not null)
            {
                Add(ImportButton("delete", T("Удалить {0} ({1} МБ)").Replace("{0}", LibraryName(library)).Replace("{1}", library.DiskMegabytes.ToString(UiCulture)), false, () => _ = DeleteLibrary(library)));
                var after = new CheckBox { Tag = "after", IsChecked = importDeleteLibraries, VerticalContentAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = T("Удалить {0} автоматически после импорта").Replace("{0}", LibraryName(library)), TextWrapping = TextWrapping.Wrap } };
                after.Click += (_, _) => importDeleteLibraries = after.IsChecked == true;
                Add(after);
            }
        }
        if (importError.Length > 0)
        {
            var error = new TextBlock { Text = importError, Foreground = ErrorInk, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
            Add(error);
        }
        if (middle is null) Top(row);
        else
        {
            Bottom(row);
            middle.Margin = new Thickness(0, importWay == ImportWay.Text ? 10 : 0, 0, 0);
            page.Children.Add(middle);
        }
        page.LastChildFill = middle is not null;
        importCentre.Children.Add(page);
        if (focused is not null) FocusImport(focused);
    }

    private Button ImportButton(string tag, string text, bool primary, Action click)
    {
        var button = new Button { Tag = tag, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0), Padding = new Thickness(11, 7, 11, 8) };
        if (primary) { button.Style = (Style)FindResource("Primary"); button.FontWeight = FontWeights.SemiBold; }
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A text with links or other parts in the places {0}, {1}.</summary>
    private void Fill(TextBlock block, string text, params Inline[] parts)
    {
        foreach (string piece in Regex.Split(T(text), @"(\{\d\})"))
            block.Inlines.Add(piece.Length == 3 && piece[0] == '{' && piece[1] - '0' < parts.Length ? parts[piece[1] - '0'] : new Run(piece));
    }

    private Hyperlink SiteLink(string text, Uri address) => MakeLink(address.Host, text, () => OpenSite(address), address.AbsoluteUri);
    private Hyperlink HintLink(string tag, string text, Action click) => MakeLink(tag, T(text), click, null);

    private static Hyperlink MakeLink(string tag, string text, Action click, string? hint)
    {
        var link = new Hyperlink(new Run(text)) { Tag = tag, Foreground = NowInk, ToolTip = hint, TextDecorations = TextDecorations.Underline };
        link.Click += (_, _) => click();
        return link;
    }

    private TextBlock Step(string text) => new() { Text = T(text), TextWrapping = TextWrapping.Wrap };

    private static StackPanel Steps(params TextBlock[] steps)
    {
        var list = new StackPanel { Margin = new Thickness(0, 9, 0, 9) };
        for (int n = 0; n < steps.Length; n++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            var number = new TextBlock { Text = n + 1 + ".", Width = 20, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 4, 0) };
            DockPanel.SetDock(number, Dock.Left);
            row.Children.Add(number);
            row.Children.Add(steps[n]);
            list.Children.Add(row);
        }
        return list;
    }

    private Grid TextPlace()
    {
        var hint = new TextBlock { Text = T("Вставьте текст: Ctrl+V") + ImportSample.Replace("{0}", T("Почта Example")), FontFamily = new FontFamily("Consolas"), FontSize = 13, LineHeight = 18.8, Foreground = PaleInk, Margin = new Thickness(12, 9, 12, 9), IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap };
        // Without undo: the keys must not stay in the memory of the field after they were read.
        var box = new TextBox { Tag = "text", AcceptsReturn = true, IsUndoEnabled = false, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 13, Padding = new Thickness(9, 8, 9, 8), MinHeight = 150, SpellCheck = { IsEnabled = false } };
        AutomationProperties.SetName(box, T("Текст или файл"));
        if (importText.Length > 0) { box.Text = importText; box.CaretIndex = importText.Length; hint.Visibility = Visibility.Collapsed; }
        box.TextChanged += (_, e) =>
        {
            importText = box.Text;
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            // A pasted text is read at once. One typed by hand is read after an empty line, when the code in it is complete.
            bool pasted = e.Changes.Any(change => change.AddedLength > 2), finished = box.Text.EndsWith("\n\n", StringComparison.Ordinal) || box.Text.EndsWith("\r\n\r\n", StringComparison.Ordinal);
            if (string.IsNullOrWhiteSpace(box.Text) || !pasted && !finished) return;
            string text = box.Text;
            Dispatcher.BeginInvoke(() => { if (ImportOpen && box.Text == text) ReadImportText(text); });
        };
        var place = new Grid();
        place.Children.Add(box);
        place.Children.Add(hint);
        return place;
    }

    private Grid PicturePlace()
    {
        var place = new Grid { MinHeight = 150, Background = Brushes.Transparent };
        place.Children.Add(new Rectangle { Fill = Paint.DropBack, Stroke = Paint.DropDash, StrokeThickness = 2, StrokeDashArray = [3, 2], RadiusX = 9, RadiusY = 9 });
        place.Children.Add(new TextBlock { Text = "Ctrl+V\n" + T("или перетащите картинку сюда"), Foreground = NowInk, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14), VerticalAlignment = VerticalAlignment.Center });
        return place;
    }

    // ----- The picture of the camera -----

    private Border CameraPlace()
    {
        var place = new Grid();
        bool on = importCamera is ImportCamera.On or ImportCamera.Read;
        // Like a mirror: it is easier to move the phone to the right place. The codes are searched in the picture as it is.
        importPicture = new Image { Source = importPixels, Stretch = Stretch.Uniform, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(-1, 1) };
        place.Children.Add(new Unmeasured { Child = importPicture });
        importMessage = new TextBlock { Text = importCameraText.Length > 0 ? importCameraText : T("Камера выключена"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = on ? Paint.CameraInkOn : Paint.CameraInk };
        AutomationProperties.SetLiveSetting(importMessage, AutomationLiveSetting.Polite);
        if (importCamera == ImportCamera.Off) importMessage.Text = T("Камера выключена");
        if (on)
        {
            place.Children.Add(new Border { Width = 122, Height = 122, BorderBrush = Paint.CameraFrame, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            place.Children.Add(new Border { Child = importMessage, Background = Paint.CameraShade, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(10, 10, 10, 9), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom });
        }
        else
        {
            importMessage.Margin = new Thickness(18);
            importMessage.VerticalAlignment = VerticalAlignment.Center;
            place.Children.Add(importMessage);
        }
        return new Border { Child = place, Background = Paint.CameraBack, CornerRadius = new CornerRadius(8), MinHeight = importNarrow ? 200 : 142, ClipToBounds = true };
    }

    /// <summary>Takes the place that is there and asks for none: a large picture must not push the buttons out of the window.</summary>
    private sealed class Unmeasured : Decorator
    {
        protected override Size MeasureOverride(Size constraint) { base.MeasureOverride(constraint); return default; }
        protected override Size ArrangeOverride(Size place) { Child?.Measure(place); return base.ArrangeOverride(place); }
    }

    private void ShowCameraFrame(CameraFrame frame)
    {
        if (importPixels is null || importPixels.PixelWidth != frame.Width || importPixels.PixelHeight != frame.Height)
            importPixels = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
        importPixels.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, frame.Width * 4, 0);
        if (importPicture is not null && !ReferenceEquals(importPicture.Source, importPixels)) importPicture.Source = importPixels;
    }

    /// <summary>The last picture may show the QR code with the keys: it is painted over, not only hidden.</summary>
    private void ClearCameraFrame()
    {
        if (importPixels is { } pixels) pixels.WritePixels(new Int32Rect(0, 0, pixels.PixelWidth, pixels.PixelHeight), new byte[pixels.PixelWidth * pixels.PixelHeight * 4], pixels.PixelWidth * 4, 0);
        importPixels = null;
        if (importPicture is not null) importPicture.Source = null;
    }

    private void ShowCameraText() { if (importMessage is not null) importMessage.Text = importCameraText; }

    private void ShowDownloaded(double part)
    {
        importDownloaded = Math.Clamp(part, 0, 1);
        if (importBar is null) return;
        importBar.ColumnDefinitions[0].Width = new GridLength(importDownloaded, GridUnitType.Star);
        importBar.ColumnDefinitions[1].Width = new GridLength(1 - importDownloaded, GridUnitType.Star);
    }

    // ----- The codes -----

    private void BuildImportCodes()
    {
        if (importCodes is null || importList is null) return;
        string? focused = importCodes.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.Tag as string : null;
        importCodes.Children.Clear();
        var fresh = importList.Codes.Where(code => code.State == OtpImportState.New).ToArray();
        var refused = importList.Codes.Where(code => code.State != OtpImportState.New).ToArray();
        int count = ImportChosen.Length;
        importCodes.Children.Add(new TextBlock { Text = fresh.Length == 0 ? T("Коды для сохранения") : T("Готово к сохранению · {0}").Replace("{0}", count.ToString(UiCulture)), FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 7) });
        if (fresh.Length == 0) importCodes.Children.Add(new TextBlock { Text = T("Пока пусто. Коды появятся здесь, как только программа их прочитает."), FontSize = 13, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 2, 14, 2) });
        for (int n = 0; n < fresh.Length; n++)
        {
            var code = fresh[n];
            string title = code.Title.Length == 0 ? T("Без названия") : code.Title;
            var words = new StackPanel { Margin = new Thickness(1, 0, 0, 0) };
            words.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (code.Login.Length > 0) words.Children.Add(new TextBlock { Text = code.Login, FontSize = 12, Foreground = QuietInk, TextTrimming = TextTrimming.CharacterEllipsis });
            var box = new CheckBox { Tag = "code" + n, IsChecked = !importLeftOut.Contains(code), Content = words, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(8, 0, 0, 0), Margin = new Thickness(14, 4, 14, 4), MinHeight = 0, ToolTip = code.Login.Length > 0 ? title + "\n" + code.Login : title };
            AutomationProperties.SetName(box, code.Login.Length > 0 ? title + ", " + code.Login : title);
            box.Click += (_, _) => { if (box.IsChecked == true) importLeftOut.Remove(code); else importLeftOut.Add(code); BuildImportCodes(); };
            importCodes.Children.Add(box);
        }
        if (refused.Length > 0)
        {
            importCodes.Children.Add(new Border { BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(14, 9, 14, 3), Padding = new Thickness(0, 8, 0, 0),
                Child = new TextBlock { Text = T("Не сохранятся · {0}").Replace("{0}", refused.Length.ToString(UiCulture)), FontSize = 12.5, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap } });
            foreach (var code in refused)
            {
                string title = code.Title.Length == 0 ? T("Без названия") : code.Title;
                var row = new DockPanel { Margin = new Thickness(14, 3, 14, 3), ToolTip = code.Login.Length > 0 ? title + "\n" + code.Login : title, Background = Brushes.Transparent };
                var why = new TextBlock { Text = T(code.State switch { OtpImportState.Known => "Уже есть", OtpImportState.BadKey => "Ошибка в ключе", _ => "Не поддерживается" }), FontSize = 12.5, Foreground = code.State == OtpImportState.Known ? QuietInk : ErrorInk, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(why, Dock.Right);
                row.Children.Add(why);
                row.Children.Add(new TextBlock { Text = title, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis });
                importCodes.Children.Add(row);
            }
        }

        var foot = new StackPanel();
        void Note(string text) => foot.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = WarningBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) });
        if (importProgress.Count > 0 && !importProgress.IsComplete && importCamera != ImportCamera.Read) Note(MissingText());
        if (PendingCount > 0 && count > 0) Note(T("Вместе с кодами сохранятся другие правки: {0}").Replace("{0}", PendingCount.ToString(UiCulture)));
        var save = ImportButton("save", count == 0 ? T("Сохранить коды") : T("Сохранить коды · {0}").Replace("{0}", count.ToString(UiCulture)), true, () => _ = SaveImported());
        save.IsEnabled = count > 0;
        foot.Children.Add(save);
        importFooter!.Child = foot;
        if (focused is not null) FocusImport(focused);
    }

    // ----- The small windows over the import -----

    private void ShowImportDialog(FrameworkElement content, double width, string name, string focus)
    {
        importLayer!.Children.Clear();
        importLayer.Children.Add(new Border { Background = ImportShade, CornerRadius = new CornerRadius(10) });
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(22, 14, 8, 14) };
        ScrollRoom.SetIsKept(scroll, true);
        var box = new Border { Child = scroll, MaxWidth = width, Background = Paint.Popup, CornerRadius = new CornerRadius(10),
            Margin = new Thickness(importNarrow ? 6 : 14, 4, importNarrow ? 6 : 14, 4), VerticalAlignment = VerticalAlignment.Center, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 34, ShadowDepth = 12, Direction = 270, Opacity = 0.35, Color = Paint.ShadowSoft.Color } };
        AutomationProperties.SetName(box, name);
        importLayer.Children.Add(box);
        importPage!.IsEnabled = false;
        importLayer.Visibility = Visibility.Visible;
        FocusImport(focus);
    }

    private void BackToImport()
    {
        if (!ImportDialogOpen) return;
        importLayer!.Visibility = Visibility.Collapsed;
        importLayer.Children.Clear();
        importPage!.IsEnabled = true;
        LeaveImportWith(false);
        FocusImport("close");
    }

    private void AskToLeaveImport()
    {
        var content = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        content.Children.Add(new TextBlock { Text = T("Закрыть без сохранения?"), FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        if (ImportTyped) content.Children.Add(new TextBlock { Text = T("Введённое, но не добавленное пропадёт."), TextWrapping = TextWrapping.Wrap });
        if (ImportChosen.Length > 0) content.Children.Add(new TextBlock { Text = T("Прочитанные коды ({0}) в хранилище не попадут.").Replace("{0}", ImportChosen.Length.ToString(UiCulture)), TextWrapping = TextWrapping.Wrap });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, -8, 0) };
        foreach (var button in new[] { ImportButton("back", T("Вернуться"), true, BackToImport), ImportButton("leave", T("Закрыть без сохранения"), false, CloseOtpImport) })
        { button.Margin = new Thickness(0, 4, 8, 0); buttons.Children.Add(button); }
        content.Children.Add(buttons);
        ShowImportDialog(content, 420, T("Закрыть без сохранения?"), "back");
    }

    /// <summary>What to do on the phone, with drawings instead of pictures of the screen.</summary>
    private void ShowPhoneHint(bool keep)
    {
        var content = new StackPanel();
        string title = T(keep ? "Не удалите коды с телефона" : "Покажите QR-код камере");
        content.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
        const string nothing = "Больше на телефоне ничего делать не нужно. Не нажмите случайно кнопку, которая удалит коды из Google Authenticator.";
        Panel pictures;
        if (keep)
        {
            content.Children.Add(new TextBlock { Text = T(nothing), TextWrapping = TextWrapping.Wrap });
            pictures = importNarrow ? new StackPanel() : new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            void Phone(string name, FrameworkElement drawing, string text)
            {
                var part = new StackPanel { Margin = importNarrow ? new Thickness(0, 0, 0, 14) : new Thickness(0, 0, 24, 0) };
                part.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
                drawing.HorizontalAlignment = HorizontalAlignment.Left;
                part.Children.Add(drawing);
                part.Children.Add(new TextBlock { Text = T(text), FontSize = 12.5, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                pictures.Children.Add(part);
            }
            Phone("Android", PhoneDrawing.Code(T, marked: true), "Если нажали «Done», выберите то же, что на iPhone.");
            Phone("iPhone", PhoneDrawing.Choice(T, older: false), "Удаление уже отмечено. Нажмите «Keep exported accounts» (оставить коды), потом «Done» (готово).");
            Phone(T("iPhone, старая версия"), PhoneDrawing.Choice(T, older: true), "Перед «Done» должно быть отмечено «Keep all exported accounts» (оставить коды), как здесь.");
        }
        else
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = T("Так выглядит экран с QR-кодом. Поднесите телефон к камере ноутбука."), TextWrapping = TextWrapping.Wrap });
            words.Children.Add(new TextBlock { Text = T("Когда все QR-коды прочитаны, закройте Google Authenticator"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Paint.AccentMark, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) });
            words.Children.Add(new TextBlock { Text = T(nothing), TextWrapping = TextWrapping.Wrap });
            var drawing = PhoneDrawing.Code(T, marked: false);
            drawing.HorizontalAlignment = HorizontalAlignment.Left;
            if (importNarrow) { pictures = new StackPanel(); words.Margin = new Thickness(0, 12, 0, 0); }
            else { pictures = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 }; }
            pictures.Children.Add(drawing);
            pictures.Children.Add(words);
        }
        pictures.Margin = new Thickness(0, 9, keep && !importNarrow ? -24 : 0, 0);
        content.Children.Add(pictures);
        var foot = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
        var ok = ImportButton("ok", T("Понятно"), true, BackToImport);
        DockPanel.SetDock(ok, Dock.Right);
        foot.Children.Add(ok);
        foot.Children.Add(new TextBlock { Text = T("На телефоне кнопки могут быть на другом языке"), FontSize = 12.5, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        content.Children.Add(foot);
        if (UiCulture.TextInfo.IsRightToLeft) content.FlowDirection = FlowDirection.RightToLeft;
        ShowImportDialog(content, keep ? 860 : 640, title, "ok");
    }

    // ----- What to do with the file and the clipboard after the import -----

    private void BuildImportNotes(string? file, bool clipboard)
    {
        OtpImportNotes.Children.Clear();
        OtpImportNotes.Margin = compact ? new Thickness(16, 2, 16, 0) : new Thickness(24, 0, 24, 0);
        if (file is not null)
            Note(T("Если вы создали файл {0} только для импорта, обязательно удалите этот файл: ключи в файле не зашифрованы.").Replace("{0}", System.IO.Path.GetFileName(file)), file,
                ("show", "Показать в папке", ShowImportedFile), ("seen", "Понятно", () => { importedFile = null; RefreshImported(session); }));
        if (clipboard) Note(T("Вы вставили текст с ключами. Этот текст остался в буфере обмена."), null, ("clear", "Очистить буфер обмена", ClearImportedClipboard));

        void Note(string text, string? detail, params (string Tag, string Text, Action Click)[] actions)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = text, Foreground = WarningBrush, TextWrapping = TextWrapping.Wrap });
            if (detail is not null) words.Children.Add(new TextBlock { Text = detail, FontSize = 12.5, Foreground = Paint.WarnDetail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = compact ? new Thickness(0, 6, 0, 0) : new Thickness(10, 0, 0, 0) };
            foreach (var action in actions)
            {
                var button = new Button { Tag = action.Tag, Content = T(action.Text), Style = (Style)FindResource("Mini"), FontSize = 13, Padding = new Thickness(10, 3, 10, 4), Margin = compact ? new Thickness(0, 0, 8, 0) : new Thickness(8, 0, 0, 0) };
                button.Click += (_, _) => action.Click();
                buttons.Children.Add(button);
            }
            var row = new DockPanel();
            DockPanel.SetDock(buttons, compact ? Dock.Bottom : Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(words);
            OtpImportNotes.Children.Add(new Border { Child = row, Background = (Brush)FindResource("PendingSaveBackground"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8) });
        }
    }
}
