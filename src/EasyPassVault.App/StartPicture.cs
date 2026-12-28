using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace EasyPassVault.App;

public enum StartPictureKind { Logo, File, Text, Folders, Codes, History, Search, Generator, Offline, Format }

/// <summary>A one-colour icon fitted into the element with its proportions kept.</summary>
public sealed class StartIcon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(StartIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(StartIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The units the icon is drawn in: a square of 256 for Phosphor Icons.</summary>
    public Size Units { get; set; } = new(256, 256);
    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Data is null) return;
        double scale = Math.Min(ActualWidth / Units.Width, ActualHeight / Units.Height);
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, (ActualWidth - Units.Width * scale) / 2, (ActualHeight - Units.Height * scale) / 2));
        drawing.DrawGeometry(Fill, null, Data);
        drawing.Pop();
    }
}

/// <summary>
/// The pictures on the cards of the start screen, drawn as in start-screens.html: 240 by 130 units, fitted into the element.
/// The names and the code in them are made up. The file is the icon of the program itself (Assets/VaultIcon.xaml).
/// </summary>
public sealed class StartPicture : DrawnPicture
{
    /// <summary>The words in the pictures, in the order <see cref="Show"/> expects their translations.</summary>
    public static readonly string[] Words = ["Работа", "Почта", "Серверы", "Дом", "почта"];

    private static readonly Brush Green = Paint.DrawAccent, PaleGreen = Paint.DrawPale, SheetLine = Paint.DrawSheetLine, Line = Paint.DrawLine, Red = Paint.DrawBad, Mint = Paint.DrawMint;
    private string[] words = Words;

    public StartPictureKind Kind { get; set; }

    public void Show(string[] translated) { words = translated; InvalidateVisual(); }

    protected override Size Units => Kind == StartPictureKind.Logo ? new(196, 236) : new(240, 130);

    protected override void Draw()
    {
        switch (Kind)
        {
            case StartPictureKind.Logo: At(-30, -10, 1, ProgramFile); break;
            case StartPictureKind.File:
                Tile(34, 6); Key(34 + 18.5 - 14.5, 6 + 18.5 - 11);
                Tile(34, 46); Sheet(34 + 18.5 - 9, 46 + 18.5 - 11.5, 18, 23, 3);
                Tile(34, 86); PaperClip(34 + 18.5 - 11.5, 86 + 18.5 - 10, 1.35);
                Stroke("M86,64.5 H122 M117,59.5 L122,64.5 L117,69.5", Green, 3);
                // The mockup's file is 72 by 90 at (140, 20); the icon of the program is a little wider.
                At(140 - 30 * .381, 20 - 10 * .381, .381, ProgramFile);
                break;
            case StartPictureKind.Text:
                Box(8, 14, 224, 102, 12, Mint, Green, 2.5);
                Box(24, 30, 88, 70, 7, Paint.DrawSheet, SheetLine, 1.5);
                foreach (double y in (double[])[39, 58, 77]) Box(33, y, 70, 14, 4, Paint.DrawField, Line);
                Dots(41, 65, 6, Green, 8, 2.3);
                Bar(38, 44.5, 34, 3.5, SheetLine); Bar(38, 82.5, 46, 3.5, SheetLine);
                Sheet(128, 30, 62, 70, 5);
                Lock(212, 62, 1.35);
                break;
            case StartPictureKind.Folders:
                for (int i = 0; i < 4; i++)
                {
                    double shift = i is 1 or 2 ? 34 : 0, y = 10 + i * 30;
                    Folder(52 + shift, y, shift > 0 ? PaleGreen : Green);
                    Write(52 + shift + 34, y + 16.5, words[i], 17, bold: shift == 0);
                }
                Stroke("M64,34 V81 H80 M64,51 H80", Paint.DrawTwig, 2);
                break;
            case StartPictureKind.Codes:
                Box(16, 30, 208, 70, 11, Paint.DrawSheet, Line);
                double x = 30;
                foreach (char letter in "413 902") x += Write(x, 77, letter.ToString(), 34, bold: true, Green) + 1;
                Pie(196, 65, 16, .72);
                break;
            case StartPictureKind.History:
                At(18, 24, 1.7, () => Stroke("M9,14 A18,18 0 1 1 6,25 M9,5 V14 H18 M24,14 V25 L32,29", Green, 3));
                Field(120, 14, 30, 9, on: true); Field(120, 51, 28, 7); Field(120, 86, 28, 8);
                break;
            case StartPictureKind.Search:
                Box(12, 14, 216, 46, 11, Paint.DrawSheet, Green, 2.5);
                At(27, 28, 1.5, () => Stroke("M0.5,5 A4.5,4.5 0 1 1 9.5,5 A4.5,4.5 0 1 1 0.5,5 Z M8.5,8.5 L12.5,12.5", Green, 1.8));
                Write(56, 44, words[4], 20);
                Box(12, 74, 216, 42, 9, Paint.DrawRow, null);
                Box(21, 81, 28, 28, 6, Paint.DrawSheet, null);
                string first = StringInfo.GetNextTextElement(words[1]);
                Write(35, 81 + 28 * .68, first, 14, bold: true, side: Side.Middle);
                Write(60, 101, words[1], 18, bold: true);
                break;
            case StartPictureKind.Generator:
                At(14, 38, 3, () =>
                {
                    Box(.5, .5, 17, 17, 4, Green, null);
                    foreach (var (cx, cy) in ((double, double)[])[(5, 5), (13, 5), (9, 9), (5, 13), (13, 13)]) Circle(cx, cy, 1.5, Paint.DrawSheet);
                });
                Box(82, 42, 146, 46, 9, Paint.DrawSheet, Green, 2);
                Write(94, 71, "vK7#mQ2xLp9", 19, font: "Consolas");
                break;
            case StartPictureKind.Offline:
                At(36, 16, 1.2, () =>
                {
                    Box(14, 0, 112, 72, 7, Paint.DrawBezel, null);
                    Box(20, 6, 100, 60, 2, Mint, null);
                    Fill("M0,76 H140 L132,85 A4,4 0 0 1 129,86 H11 A4,4 0 0 1 8,85 Z", Paint.DrawBase);
                });
                At(120, 64, 1.15, () =>
                {
                    Stroke("M-17,-8 A24,24 0 0 1 17,-8 M-10.5,0 A15,15 0 0 1 10.5,0", Green, 4);
                    Circle(0, 9, 3.4, Green);
                    Stroke("M-15,-19 L16,13", Mint, 9);
                    Stroke("M-15,-19 L16,13", Red, 3.6);
                });
                break;
            case StartPictureKind.Format:
                At(120, 63, 2.15, () => { Fill("M0,-24 L20,-16 V0 C20,13 11,21 0,26 C-11,21 -20,13 -20,0 V-16 Z", Green); Lock(0, 0, 1.25); });
                break;
        }
    }

    // ----- Parts -----

    private void Lock(double x, double y, double scale) => At(x, y, scale, () =>
    {
        Stroke("M-4,-1 V-5 A4,4 0 0 1 4,-5 V-1", Paint.BrandLock, 2, round: false);
        Box(-6.5, -1.5, 13, 10, 1.5, Paint.BrandLock, null);
        Circle(0, 3, 1.4, Paint.BrandLockHole);
    });

    private void Tile(double x, double y) => Box(x, y, 37, 37, 8, Paint.DrawSheet, Line, 1.5);
    private void Key(double x, double y) => At(x, y, 1, () => Stroke("M1,10 A5,5 0 1 1 11,10 A5,5 0 1 1 1,10 Z M11,10 H25 M20,10 V15 M25,10 V14", Green, 2.6));
    private void PaperClip(double x, double y, double scale) => At(x, y, scale, () => Stroke("M11,4 L4.5,10.5 a3,3 0 0 0 4.2,4.2 L16,7.4 a5,5 0 0 0 -7,-7 L1.8,7.5", Green, 1.7));

    private void Sheet(double x, double y, double width, double height, int lines)
    {
        Box(x, y, width, height, 5, Paint.DrawSheet, SheetLine, 1.5);
        double[] parts = [.68, .56, .66, .4, .6];
        for (int i = 0; i < lines; i++) Box(x + width * .16, y + height * (.17 + i * .72 / lines), width * parts[i], Math.Max(2.5, height * .05), height * .02, SheetLine, null);
    }

    private void Field(double x, double y, double height, int dots, bool on = false)
    {
        Box(x, y, 104, height, 7, on ? Paint.DrawSheet : Paint.DrawQuiet, on ? Green : Line, on ? 2 : 1.5);
        Dots(x + 14, y + height / 2, dots, on ? Green : Paint.DrawDots, 9, 2.9);
    }

    private void Pie(double x, double y, double radius, double part)
    {
        Circle(x, y, radius, Paint.DrawSpot);
        double angle = 2 * Math.PI * part;
        Fill(FormattableString.Invariant($"M{x},{y} V{y - radius} A{radius},{radius} 0 {(part > .5 ? 1 : 0)} 1 {x + radius * Math.Sin(angle)},{y - radius * Math.Cos(angle)} Z"), Green);
    }
}
