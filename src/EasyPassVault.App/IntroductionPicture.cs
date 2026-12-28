using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// The pictures of the first opening, drawn as in window-onboarding-final.html: 640 by 300 units. Each is played once and stops at
/// the finished picture: everything in it is a function of <see cref="Moment"/>. The names and passwords in them are made up.
/// </summary>
public sealed class IntroductionPicture : DrawnPicture
{
    private const double Finished = 1000;
    public static readonly DependencyProperty MomentProperty = DependencyProperty.Register(nameof(Moment), typeof(double), typeof(IntroductionPicture), new FrameworkPropertyMetadata(Finished, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Seconds since the beginning; after the end the finished picture stays.</summary>
    public double Moment { get => (double)GetValue(MomentProperty); set => SetValue(MomentProperty, value); }

    private const string Cloud = "M52,150 a42,42 0 0 1 -4,-83 a62,62 0 0 1 118,-16 a50,50 0 0 1 14,99 z", Pointer = "M0,0 v42 l10,-9 7,16 8,-3.5 -7,-16 h14 z";
    private static readonly Brush Green = Paint.DrawAccent, Pastel = Paint.DrawPale, Sheet = Paint.DrawSheet, Line = Paint.DrawLine, Dark = Paint.DrawDark, Bad = Paint.DrawBad;
    private Func<string, string> translate = text => text;
    private Introduction about = new([], 3, true, true, true);
    private IntroductionStep step;

    protected override Size Units => new(640, 300);

    internal void Show(IntroductionStep step, Introduction about, Func<string, string> translate, bool moves)
    {
        (this.step, this.about, this.translate) = (step, about, translate);
        BeginAnimation(MomentProperty, null);
        Moment = Finished;
        if (moves) BeginAnimation(MomentProperty, new DoubleAnimation(0, Length, TimeSpan.FromSeconds(Length)));
        InvalidateVisual();
    }

    /// <summary>When nothing moves any more.</summary>
    private double Length => step switch { IntroductionStep.Files => Deleted + Usual, IntroductionStep.Copy => 3.4, IntroductionStep.Save => 3.1, _ => 2.3 };

    protected override void Draw()
    {
        switch (step)
        {
            case IntroductionStep.Save: DrawSave(); break;
            case IntroductionStep.Files: DrawFiles(); break;
            case IntroductionStep.Copy: DrawCopy(); break;
            case IntroductionStep.Anywhere: DrawAnywhere(); break;
            case IntroductionStep.Ready: DrawReady(); break;
            default: DrawThemes(-151); break;
        }
    }

    // ----- Movement -----

    private const double Usual = .5;

    /// <summary>From 0 to 1, quickly at first.</summary>
    private double Since(double start, double length = Usual) { double part = Math.Clamp((Moment - start) / length, 0, 1); return 1 - (1 - part) * (1 - part); }
    private void Appear(double start, Action draw) => Pale(Since(start), draw);
    /// <summary>Appears on the way from another place.</summary>
    private void Come(double start, double fromX, double fromY, Action draw, double length = Usual) { double part = Since(start, length); Pale(part, () => At(fromX * (1 - part), fromY * (1 - part), 1, draw)); }
    /// <summary>A button is pressed: smaller in the middle of the time and as it was at the end.</summary>
    private void Press(double start, double length, double x, double y, Action draw)
    {
        double part = Math.Clamp((Moment - start) / length, 0, 1), size = 1 - .06 * Math.Sin(Math.PI * part);
        Under(new ScaleTransform(size, size, x, y), draw);
    }

    // ----- 1: an edit, the button, the edit is in the file -----

    private void DrawSave()
    {
        Box(60, 42, 270, 216, 12, Sheet, Line, 1.5);
        Bar(82, 64, 96, 10, Line);
        Box(82, 88, 226, 46, 8, Paint.DrawField, Line, 1.5);
        Appear(.4, () => Box(82, 88, 226, 46, 8, Paint.WarnFieldBack, Paint.ChangedLine, 2.5));
        Dots(102, 111, 6, Green, 15, 4.6);
        Appear(.7, () => Dots(192, 111, 4, Green, 15, 4.6));
        Press(1.6, Usual, 195, 195, () => SaveButton(82, 164, 226, 62, 25));
        Come(1.1, 70, 60, () => Mouse(268, 206));
        Arrow(354, 418, 150, 2.1);
        ProgramFile(446, 66, 140);
        Mark(580, 70, 2.6, good: true);
    }

    private void SaveButton(double x, double y, double width, double height, double size)
    {
        Box(x, y, width, height, 10, Green, null);
        Write(x + width / 2, y + height / 2 + size * .36, translate("Сохранить"), size, bold: true, Paint.OnAccent, Side.Middle, within: width - 24);
    }

    private void Mouse(double x, double y) => At(x, y, 1, () => Fill(Pointer, Dark, Sheet, 2.5));
    private void Arrow(double from, double to, double y, double start) => Appear(start, () => Stroke(FormattableString.Invariant($"M{from},{y} H{to - 2} M{to - 14},{y - 13} L{to},{y} L{to - 14},{y + 13}"), Green, 5));

    /// <summary>A tick or a cross in a circle.</summary>
    private void Mark(double x, double y, double start, bool good) => Appear(start, () => At(x, y, 1, () =>
    {
        Circle(0, 0, 22, good ? Green : Bad, Paint.CardGood, 4);
        Stroke(good ? "M-10,1 L-3,8 L11,-7" : "M-8,-8 L8,8 M8,-8 L-8,8", good ? Paint.OnAccent : Paint.CardGood, 4.5);
    }));

    // ----- 2: saves one after another. The new file comes to the top, the setting tells how many stay, the oldest goes away -----

    private const double Row = 40, Pause = 1.1;
    private const int Shown = 3; // So many previous files have a row of their own, of more only a few and "и ещё".
    private int Past => Math.Max(1, about.PastFiles);
    private bool Few => Past <= Shown;
    private int Saves => Few ? Past + 1 : 1;
    private double Born(int save) => .5 + save * Pause;
    private double Deleted => Born(Saves - 1) + .5;

    private void DrawFiles()
    {
        double pressed = 1;
        for (int save = 0; save < Saves; save++) pressed -= .07 * Math.Max(0, 1 - Math.Abs(Moment - Born(save)) / .15);
        Under(new ScaleTransform(pressed, pressed, 108, 149), () => SaveButton(22, 120, 172, 58, 24));
        Mouse(164, 158);
        Stroke("M208,149 H236 M225,137 L238,149 L225,161", Green, 5);
        FolderBack(252, 32, 364, 252, 96);

        // The rows as they were before the first save, from the top; 0 stands for "и ещё".
        int[] before = Few ? [1] : [Past + 1, Past, 0, 1];
        for (int n = 0; n < before.Length; n++)
        {
            int file = before[n]; bool oldest = n == before.Length - 1;
            At(0, Row * (n + Pushed(0)), 1, () =>
            {
                if (file == 0) { Pale(.75, () => Write(306, 100, translate("и ещё {0}").Replace("{0}", (Past - 2).ToString(CultureInfo.InvariantCulture)), 18, within: 290)); return; }
                double gone = oldest ? Since(Deleted) : 0;
                Pale(1 - gone, () => FileRow(file, isNew: n == 0 ? 1 - Since(Born(0), .1) : 0));
                Pale(gone, () => DeletedRow(file));
            });
        }
        for (int save = 0; save < Saves; save++)
        {
            int file = (Few ? 2 : Past + 2) + save, next = save + 1; bool last = next == Saves;
            double part = Since(Born(save) + .15, .3);
            Pale(part, () => At(0, Row * Pushed(next) - 20 * (1 - part), 1, () => FileRow(file, isNew: last ? 1 : 1 - Since(Born(next), .1), bold: last)));
        }
    }

    /// <summary>How many rows down the later saves have moved a file.</summary>
    private double Pushed(int from) { double rows = 0; for (int save = from; save < Saves; save++) rows += Since(Born(save), .3); return rows; }

    private static string FileName(int version) => $"demo-vault_v{version.ToString(CultureInfo.InvariantCulture)}.kdbx";

    private void FileRow(int version, double isNew, bool bold = false)
    {
        Pale(isNew, () =>
        {
            Box(260, 74, 348, 37, 8, Paint.GoodBack, null);
            Write(596, 99, translate("новый"), 18, color: Paint.GoodInk, side: Side.Right, within: 92);
        });
        ProgramFile(270, 78, 25);
        Write(306, 100, FileName(version), 20, bold, within: 190);
    }

    private void DeletedRow(int version)
    {
        Box(260, 74, 348, 37, 8, Paint.BadBack, null);
        Pale(.45, () => ProgramFile(270, 78, 25));
        double width = Write(306, 100, FileName(version), 20, color: Paint.BadInk, within: 190);
        Stroke(FormattableString.Invariant($"M304,94 H{308 + width}"), Paint.BadInk, 2, round: false);
        Write(596, 99, translate("удалён"), 18, bold: true, Paint.BadInk, Side.Right, within: 92);
    }

    private void FolderBack(double x, double y, double width, double height, double tab)
    {
        Fill(FormattableString.Invariant($"M{x},{y + 10} a10,10 0 0 1 10,-10 h{tab - 24} l14,14 H{x + width - 10} a10,10 0 0 1 10,10 V{y + height - 10} a10,10 0 0 1 -10,10 H{x + 10} a10,10 0 0 1 -10,-10 z"), Pastel);
        Box(x, y + 24, width, height - 24, 10, Sheet, Pastel, 2);
    }

    // ----- 3: the copy is in the folder of a cloud, the computer breaks, in the cloud it is whole -----

    private void DrawCopy()
    {
        double shaken = Math.Clamp((Moment - 1.9) / Usual, 0, 1), side = Math.Sin(2 * Math.PI * shaken);
        var shake = new TransformGroup { Children = { new RotateTransform(-side, 176, 144), new TranslateTransform(-5 * side, 0) } };
        Under(shake, () =>
        {
            Box(52, 44, 248, 172, 12, Paint.DrawBezel, null);
            Box(63, 55, 226, 150, 4, Sheet, null);
            Fill("M28,222 H324 L312,240 a8,8 0 0 1 -7,4 H47 a8,8 0 0 1 -7,-4 z", Paint.DrawBase);
        });
        Pale(1 - .78 * Since(2.3), () =>
        {
            Fill("M96,78 a7,7 0 0 1 7,-7 h40 l10,10 h96 a7,7 0 0 1 7,7 v66 a7,7 0 0 1 -7,7 h-146 a7,7 0 0 1 -7,-7 z", Pastel);
            ProgramFile(154, 91, 46);
            Write(176, 188, "Google Drive", 20, bold: true, side: Side.Middle, within: 206);
        });
        Arrow(338, 398, 142, .4);
        At(398, 42, 1, () => Fill(Cloud, Sheet, Green, 3));
        Come(.8, -150, 0, () => ProgramFile(478, 88, 74), .8);
        Appear(2.3, () => Stroke("M192,44 L166,98 L206,136 L160,176 L186,240", Bad, 6));
        Mark(298, 48, 2.3, good: false);
        Mark(596, 80, 2.9, good: true);
    }

    // ----- 4: the passwords are seen in the open program; the file is closed wherever it lies -----

    private void DrawAnywhere()
    {
        Box(28, 52, 230, 196, 12, Sheet, Line, 1.5);
        Fill("M29,88 V64 a11,11 0 0 1 11,-11 H246 a11,11 0 0 1 11,11 V88 Z", Paint.DrawField);
        Stroke("M29,88 H257", Line, 1.5, round: false);
        ProgramFile(42, 58, 21);
        Bar(74, 66, 84, 9, Pastel);
        string[] passwords = ["Kd7#pQ2x", "vM4!tR9z", "hB6&wN3c"];
        for (int n = 0; n < passwords.Length; n++)
        {
            double y = 106 + 46 * n; string password = passwords[n];
            Box(44, y, 198, 36, 7, Paint.DrawField, Line, 1.5);
            Appear(.3 + .2 * n, () => Write(58, y + 25, password, 20, font: "Consolas"));
        }
        Arrow(272, 306, 146, 1);
        Place(320, 1.2, translate("Флешка"), () =>
        {
            Box(352, 80, 32, 16, 2, Paint.DrawField, Pastel, 2.5);
            Box(340, 95, 56, 76, 9, Sheet, Green, 2.5);
            ProgramFile(351, 111, 34);
        });
        Place(424, 1.5, translate("Облако"), () => { At(430, 86, .38, () => Fill(Cloud, Sheet, Green, 2.5 / .38)); ProgramFile(459, 104, 30); });
        Place(528, 1.8, "Telegram", () =>
        {
            Fill("M540,92 a9,9 0 0 1 9,-9 h54 a9,9 0 0 1 9,9 v68 a9,9 0 0 1 -9,9 h-42 l-14,10 v-10 a9,9 0 0 1 -7,-9 z", Paint.DrawMint, Green, 2.5);
            ProgramFile(559, 103, 34);
        });
    }

    private void Place(double x, double start, string name, Action draw) => Come(start, 0, 40, () =>
    {
        Box(x, 70, 96, 112, 12, Sheet, Line, 1.5);
        draw();
        Write(x + 48, 214, name, 19, side: Side.Middle, within: 98);
    });

    // ----- 5: what is on, and the program in several themes -----

    private void DrawReady()
    {
        string[] on = [.. about.History ? ["История"] : Array.Empty<string>(), .. about.Basket ? ["Корзина"] : Array.Empty<string>()];
        double height = 24 + 56 * on.Length, top = 150 - height / 2;
        Box(36, top, 264, height, 12, Sheet, Line, 1.5);
        for (int n = 0; n < on.Length; n++)
        {
            double y = top + 24 + 56 * n;
            if (n > 0) Stroke(FormattableString.Invariant($"M56,{y - 12} H280"), Line, 1.5, round: false);
            Write(56, y + 23, translate(on[n]), 21, within: 156);
            Box(222, y, 58, 32, 16, Green, null);
            Circle(238 + 26 * Since(.3 + .2 * n), y + 16, 12, Paint.OnAccent);
        }
        DrawThemes(0);
    }

    private static readonly (string Theme, string[] Folders, double X, double Y, double Start)[] Windows =
    [
        ("gruvbox", [nameof(Paint.Accent), nameof(Paint.FolderGreen), nameof(Paint.FolderBlue)], 414, 22, 1.5), ("nord", [nameof(Paint.Accent), nameof(Paint.FolderPink), nameof(Paint.FolderGreen)], 376, 80, 1.25),
        (ThemeNames.Default, [nameof(Paint.Accent), nameof(Paint.FolderOrange), nameof(Paint.FolderBlue)], 338, 138, 1)
    ];

    private void DrawThemes(double shift) { foreach (var (theme, folders, x, y, start) in Windows) Come(start, 0, 40, () => At(x + shift, y, 1, () => ProgramIn(theme, folders))); }

    /// <summary>The program in the colours of a theme, whatever the present one is. The former format has no colours of folders.</summary>
    private void ProgramIn(string theme, string[] folders)
    {
        Brush Ink(string name) { var brush = new SolidColorBrush(Themes.ColorOf(theme, name)); brush.Freeze(); return brush; }
        Brush line = Ink(nameof(Paint.CardLine)), ink = Ink(nameof(Paint.Text)), quiet = Ink(nameof(Paint.TextMuted));
        Box(0, 0, 190, 132, 10, Ink(nameof(Paint.Surface)), line, 2);
        Fill("M1,28 H62 V131 H10 a9,9 0 0 1 -9,-9 Z", Ink(nameof(Paint.Panel)));
        Stroke("M1,28 H189", line, 1.5, round: false);
        Bar(12, 11, 54, 8, ink);
        Box(142, 7, 38, 15, 4, Ink(nameof(Paint.Accent)), null);
        for (int n = 0; n < folders.Length; n++) Folder(19, 40 + 28 * n, Ink(about.FolderColours ? folders[n] : folders[0]));
        Write(76, 70, "Аа", 30, bold: true, ink, within: 100);
        Pale(.5, () => { Bar(76, 86, 96, 9, quiet); Bar(76, 104, 68, 9, quiet); });
    }
}

/// <summary>
/// What will be in the chosen folder, drawn as in window-create-vault-2.html: 640 by 214 units. The file that is made now, and pale
/// the ones that later saves add to it, if the settings are so.
/// </summary>
public sealed class NewVaultPicture : DrawnPicture
{
    private const double Left = 150, Body = 340;
    private string folder = "", name = "", now = "", later = "";
    private int next;
    private bool versions;

    /// <summary>In a narrow window without the empty places at the sides, so the names stay large enough.</summary>
    internal bool Close { get => close; set { close = value; InvalidateVisual(); } }
    private bool close;

    protected override Size Units => new(close ? 500 : 640, 214);
    /// <summary>The height for a width.</summary>
    internal double HeightFor(double width) => Math.Round(width * Units.Height / Units.Width);

    /// <param name="next">How many files the next saves add before the first of them is deleted; two are drawn at most.</param>
    internal void Show(string folder, string name, bool versions, int next, string now, string later)
    {
        (this.folder, this.name, this.versions, this.next, this.now, this.later) = (folder, name.Length > 0 ? name : "…", versions, Math.Min(next, 2), now, later);
        InvalidateVisual();
    }

    protected override void Draw() => At(close ? -136 : 0, 0, 1, DrawFolder);

    private void DrawFolder()
    {
        string title = Short(folder, 17, true, 300 - 36);
        double tab = Math.Clamp(WidthOf(title, 17, bold: true) + 26, 40, 300), top = next == 2 ? 69 : next == 1 ? 90 : 111;
        Fill(FormattableString.Invariant($"M{Left},32 a10,10 0 0 1 10,-10 h{tab} l14,14 H{Left + Body - 10} a10,10 0 0 1 10,10 v146 a10,10 0 0 1 -10,10 h-{Body - 20} a10,10 0 0 1 -10,-10 z"), Paint.DrawPale);
        Write(Left + 16, 44, title, 17, bold: true, Paint.DrawDark, within: 300);
        Box(Left, 56, Body, 146, 10, Paint.DrawSheet, Paint.DrawPale, 2);
        for (int n = 0; n <= next; n++) { double y = top + 42 * n; int version = n + 1; Pale(n == 0 ? 1 : .45, () => Row(y, version, version == 1)); }
        if (next == 0) return;
        Write(506, top + 21, now, 16, within: 126);
        double from = top + 43, to = top + 42 * next + 30, middle = (from + to) / 2;
        Stroke(FormattableString.Invariant($"M500,{from} q8,0 8,10 V{middle - 8} q0,8 7,8 q-7,0 -7,8 V{to - 10} q0,10 -8,10"), Paint.DrawPale, 2);
        Write(522, middle + 6, later, 16, within: 112);
    }

    private void Row(double y, int version, bool made)
    {
        if (made) Box(160, y - 5, 320, 38, 8, Paint.GoodBack, null);
        ProgramFile(172, y, 24);
        string end = versions ? $"_v{version.ToString(CultureInfo.InvariantCulture)}.kdbx" : ".kdbx";
        // The end tells the files from each other, so it is the name that is shortened.
        Write(208, y + 21, Short(name, 19, made, 264 - WidthOf(end, 19, made)) + end, 19, made, within: 264);
    }

    private string Short(string text, double size, bool bold, double room)
    {
        if (WidthOf(text, size, bold) <= room) return text;
        var letters = StringInfo.ParseCombiningCharacters(text);
        for (int n = letters.Length - 1; n > 0; n--) if (WidthOf(text[..letters[n]] + "…", size, bold) <= room) return text[..letters[n]].TrimEnd() + "…";
        return "…";
    }
}
