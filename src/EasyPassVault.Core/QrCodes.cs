using System.Diagnostics;
using ZXing;
using ZXing.Common;
using ZXing.Multi.QrCode;
using ZXing.QrCode;

namespace EasyPassVault.Core;

/// <summary>What a picture with QR codes gives to the "Authenticator (OTP)" section.</summary>
/// <param name="Codes">Links otpauth://totp/… that can be added.</param>
/// <param name="Problem">Why there is nothing to add; null when there is. It never repeats what is inside a code.</param>
public sealed record QrFindings(IReadOnlyList<OtpInput> Codes, string? Problem);

/// <summary>
/// Finds QR codes in a picture, for example in a screenshot of a whole page. Works on grey pixels in memory only:
/// nothing is written anywhere and what is found goes only to the caller. The codes are read by ZXing.Net.
/// </summary>
public static class QrCodes
{
    /// <summary>The largest picture that is read: an 8K screen with a margin.</summary>
    public const int MaxPixels = 40_000_000;
    /// <summary>The largest picture file that is read into memory.</summary>
    public const int MaxFileBytes = 64 * 1024 * 1024;

    private static readonly Dictionary<DecodeHintType, object> Hints = new() { [DecodeHintType.TRY_HARDER] = true };

    /// <summary>
    /// The texts of all codes found, without repeats. <paramref name="grey"/> holds one byte per pixel, row by row; 255 is white.
    /// Every size of the picture is looked through, because a code missed at one size is often read at another and because
    /// there may be several codes. If nothing is found, the picture is also looked through piece by piece.
    /// </summary>
    public static IReadOnlyList<string> Read(byte[] grey, int width, int height, TimeSpan budget)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels || grey.Length < width * height)
            throw new ArgumentException("Unexpected size of the picture.");
        var found = new List<string>();
        var watch = Stopwatch.StartNew();
        // Small codes need a larger picture, large and blurred ones a smaller one.
        foreach (int scale in new[] { 1, 2, 3, -2 })
        {
            if (watch.Elapsed > budget) return found;
            if (scale > 0 && (long)width * height * scale * scale > MaxPixels) continue;
            if (scale < 0 && Math.Min(width, height) / -scale < 100) continue;
            byte[] picture = scale == 1 ? grey : Resize(grey, width, height, scale);
            var (w, h) = scale > 0 ? (width * scale, height * scale) : (width / -scale, height / -scale);
            Scan(picture, w, h, found);
            if (!ReferenceEquals(picture, grey)) Array.Clear(picture);
        }
        if (found.Count == 0 && Math.Max(width, height) > 700) ScanPieces(grey, width, height, budget - watch.Elapsed, found);
        return found;
    }

    /// <summary>One look at a picture of the camera: the next one comes at once, so what was missed here is read there.</summary>
    public static IReadOnlyList<string> ReadFrame(byte[] grey, int width, int height)
    {
        if (width <= 0 || height <= 0 || grey.Length < width * height) return [];
        var plain = new RGBLuminanceSource(grey, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        foreach (var binarizer in new Binarizer[] { new HybridBinarizer(plain), new GlobalHistogramBinarizer(plain) })
        {
            try { if (new QRCodeReader().decode(new BinaryBitmap(binarizer), Hints) is { Text.Length: > 0 } one) return [one.Text]; }
            catch (Exception ex) when (IsUnreadable(ex)) { }
        }
        return [];
    }

    /// <summary>Overlapping pieces, enlarged twice: around a small code there is less of the page that looks like one.</summary>
    private static void ScanPieces(byte[] grey, int width, int height, TimeSpan budget, List<string> found)
    {
        var watch = Stopwatch.StartNew();
        const int size = 600, step = 300;
        for (int top = 0; top == 0 || top + size - step < height; top += step)
            for (int left = 0; left == 0 || left + size - step < width; left += step)
            {
                if (watch.Elapsed > budget) return;
                int w = Math.Min(size, width - left), h = Math.Min(size, height - top);
                var piece = new byte[w * h];
                for (int y = 0; y < h; y++) Array.Copy(grey, (top + y) * width + left, piece, y * w, w);
                byte[] enlarged = Resize(piece, w, h, 2);
                Scan(enlarged, w * 2, h * 2, found);
                Array.Clear(piece); Array.Clear(enlarged);
            }
    }

    private static void Scan(byte[] grey, int width, int height, List<string> found)
    {
        LuminanceSource plain = new RGBLuminanceSource(grey, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        foreach (var source in new[] { plain, plain.invert() }) // Dark pages may show a light code on a dark background.
            foreach (var binarizer in new Binarizer[] { new HybridBinarizer(source), new GlobalHistogramBinarizer(source) })
            {
                var picture = new BinaryBitmap(binarizer);
                try { Add(new QRCodeMultiReader().decodeMultiple(picture, Hints)); } catch (Exception ex) when (IsUnreadable(ex)) { }
                try { if (new QRCodeReader().decode(picture, Hints) is { } one) Add([one]); } catch (Exception ex) when (IsUnreadable(ex)) { }
            }

        void Add(Result[]? results)
        {
            foreach (var result in results ?? [])
                if (!string.IsNullOrEmpty(result.Text) && !found.Contains(result.Text)) found.Add(result.Text);
        }
    }

    // A page may contain shapes that look like a part of a code; the library then stops with one of these.
    private static bool IsUnreadable(Exception ex) => ex is ReaderException or IndexOutOfRangeException or ArgumentException
        or InvalidOperationException or OverflowException or DivideByZeroException;

    /// <summary>Enlarges with smooth edges (2, 3) or averages squares of pixels (-2).</summary>
    private static byte[] Resize(byte[] grey, int width, int height, int scale)
    {
        if (scale < 0)
        {
            int k = -scale, w = width / k, h = height / k;
            var small = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sum = 0;
                    for (int dy = 0; dy < k; dy++) for (int dx = 0; dx < k; dx++) sum += grey[(y * k + dy) * width + x * k + dx];
                    small[y * w + x] = (byte)(sum / (k * k));
                }
            return small;
        }
        int outWidth = width * scale, outHeight = height * scale;
        var large = new byte[outWidth * outHeight];
        Parallel.For(0, outHeight, y =>
        {
            float sourceY = Math.Clamp((y + 0.5f) / scale - 0.5f, 0, height - 1);
            int top = (int)sourceY, bottom = Math.Min(top + 1, height - 1);
            float partY = sourceY - top;
            for (int x = 0; x < outWidth; x++)
            {
                float sourceX = Math.Clamp((x + 0.5f) / scale - 0.5f, 0, width - 1);
                int left = (int)sourceX, right = Math.Min(left + 1, width - 1);
                float partX = sourceX - left;
                float above = grey[top * width + left] * (1 - partX) + grey[top * width + right] * partX;
                float below = grey[bottom * width + left] * (1 - partX) + grey[bottom * width + right] * partX;
                large[y * outWidth + x] = (byte)(above * (1 - partY) + below * partY + 0.5f);
            }
        });
        return large;
    }

    /// <summary>Sorts the texts of the codes into those that can be added and the reason why there are none.</summary>
    public static QrFindings Sort(IReadOnlyList<string> texts)
    {
        var codes = new List<OtpInput>();
        string? problem = null;
        foreach (string text in texts)
        {
            if (!OtpInput.IsLink(text)) continue;
            try { codes.Add(OtpInput.Parse(text)); }
            catch (VaultException ex) { problem ??= ex.Message; }
        }
        if (codes.Count > 0) return new(codes, null);
        return new([], problem ?? (texts.Count == 0 ? "QR-код не найден. Увеличьте страницу или выделите только код"
            : "Это QR-код не для входа по коду. Его содержимое не открывалось"));
    }
}
