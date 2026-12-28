using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>Turns a picture into the grey pixels <see cref="QrCodes"/> reads. In memory only; buffers are cleared after use.</summary>
internal static class QrPicture
{
    public const string FileFilter = "*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff";
    private const string Unreadable = "Не удалось прочитать картинку: формат не поддерживается или файл повреждён";
    private const string TooLarge = "Картинка слишком большая. Выделите на снимке только QR-код";
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(8);

    /// <summary>Runs off the UI thread, so the picture must be frozen.</summary>
    public static QrFindings Find(BitmapSource picture) => QrCodes.Sort(Texts(picture));
    public static QrFindings Find(string path) => QrCodes.Sort(Texts(path));

    /// <summary>The texts of all QR codes in the picture.</summary>
    public static IReadOnlyList<string> Texts(BitmapSource picture)
    {
        int width = picture.PixelWidth, height = picture.PixelHeight;
        if ((long)width * height > QrCodes.MaxPixels) throw new VaultException(TooLarge);
        byte[] grey = ToGrey(picture, width, height);
        try { return QrCodes.Read(grey, width, height, Budget); }
        finally { CryptographicOperations.ZeroMemory(grey); }
    }

    public static IReadOnlyList<string> Texts(string path)
    {
        byte[] bytes;
        try
        {
            if (new FileInfo(path).Length > QrCodes.MaxFileBytes) throw new VaultException(TooLarge);
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { throw new VaultException(Unreadable, ex); }
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            // Without a cache only the header is read here: the size is checked before the pixels are unpacked.
            return Texts(BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None).Frames[0]);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException
            or IOException or System.Runtime.InteropServices.COMException or OverflowException)
        { throw new VaultException(Unreadable, ex); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static byte[] ToGrey(BitmapSource picture, int width, int height)
    {
        BitmapSource source = picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var grey = new byte[width * height];
        // Some programs put screenshots on the clipboard with the transparency of every pixel left at zero.
        if (!Fill(opaque: false)) Fill(opaque: true);
        return grey;

        bool Fill(bool opaque)
        {
            const int rows = 128;
            var strip = new byte[width * 4 * Math.Min(rows, height)];
            bool visible = false;
            for (int top = 0; top < height; top += rows)
            {
                int count = Math.Min(rows, height - top);
                source.CopyPixels(new Int32Rect(0, top, width, count), strip, width * 4, 0);
                for (int i = 0, target = top * width; i < width * count * 4; i += 4, target++)
                {
                    int value = (strip[i] * 29 + strip[i + 1] * 150 + strip[i + 2] * 77) >> 8, alpha = opaque ? 255 : strip[i + 3];
                    visible |= alpha != 0;
                    grey[target] = (byte)((value * alpha + 255 * (255 - alpha)) / 255); // Transparent places are white.
                }
            }
            CryptographicOperations.ZeroMemory(strip);
            return visible;
        }
    }
}
