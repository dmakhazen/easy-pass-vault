using System.IO;
using System.Text;
using EasyPassVault.Core;

/// <summary>Made-up codes, exports and cameras for the tests of the import. Nothing here ever belonged to a real account.</summary>
internal static class ImportSamples
{
    public sealed record Account(string Name, string Issuer, byte[] Secret, int Algorithm = 1, int Digits = 1, int Type = 2);

    /// <summary>The text of extract_otp_secrets: three good codes, one that may be in the vault, a damaged key and a code by counter.</summary>
    public const string Text = """
        Name:    demo@example.com
        Secret:  DEMODEMODEMODEMO
        Issuer:  Почта Example
        Type:    totp

        Name:    dev@example.com
        Secret:  SAMPLESAMPLESAMP
        Issuer:  Репозиторий Demo
        Type:    totp

        Name:    Хостинг Sample:admin@example.org
        Secret:  TESTTESTTESTTEST
        Type:    totp

        Name:    demo-user
        Secret:  BANKDEMOBANKDEMO
        Issuer:  Банк Demo
        Type:    totp

        Name:    team@example.net
        Secret:  DEMO-0189-DEMO
        Issuer:  Облако Test
        Type:    totp

        Name:    old-token
        Secret:  TOKENTOKENTOKENT
        Issuer:  Токен Demo
        Type:    hotp
        Counter: 4

        """;

    /// <summary>otp.json of the same program with the same codes.</summary>
    public static string Json() => System.Text.Json.JsonSerializer.Serialize(Text.ReplaceLineEndings("\n").Trim().Split("\n\n").Select(block =>
    {
        string Field(string name) => block.Split('\n').FirstOrDefault(line => line.StartsWith(name + ":"))?[(name.Length + 1)..].Trim() ?? "";
        return new { name = Field("Name"), secret = Field("Secret"), issuer = Field("Issuer"), type = Field("Type"), counter = Field("Counter") is { Length: > 0 } number ? int.Parse(number) : (int?)null, url = "" };
    }), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    public static byte[] Bytes(string base32)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in base32)
        {
            buffer = (buffer << 5 | "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c)) & 0xFFFF;
            if ((bits += 5) >= 8) bytes.Add((byte)(buffer >> (bits -= 8)));
        }
        return [.. bytes];
    }

    public static readonly Account Mail = new("demo@example.com", "Почта Example", Bytes("DEMODEMODEMODEMO")), Repository = new("dev@example.com", "Репозиторий Demo", Bytes("SAMPLESAMPLESAMP")),
        Hosting = new("Хостинг Sample:admin@example.org", "", Bytes("TESTTESTTESTTEST")), Bank = new("demo-user", "Банк Demo", Bytes("BANKDEMOBANKDEMO")), Token = new("old-token", "Токен Demo", Bytes("TOKENTOKENTOKENT"), Type: 1);

    /// <summary>One QR code of an export from Google Authenticator.</summary>
    public static string Export(int batch, int index, int count, params Account[] accounts) => "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String(ExportBytes(batch, index, count, accounts)));

    public static byte[] ExportBytes(int batch, int index, int count, params Account[] accounts)
    {
        var all = new List<byte>();
        foreach (var account in accounts)
        {
            var one = new List<byte>();
            Piece(one, 1, account.Secret); Piece(one, 2, Encoding.UTF8.GetBytes(account.Name)); Piece(one, 3, Encoding.UTF8.GetBytes(account.Issuer));
            Number(one, 4, account.Algorithm); Number(one, 5, account.Digits); Number(one, 6, account.Type);
            Piece(all, 1, [.. one]);
        }
        Number(all, 2, 1); Number(all, 3, count);
        if (index > 0) Number(all, 4, index); // The first one leaves its number out, as the phone does.
        Number(all, 5, batch);
        return [.. all];
        static void Number(List<byte> to, int field, long value) { Raw(to, field << 3); Raw(to, value); }
        static void Piece(List<byte> to, int field, byte[] bytes) { Raw(to, field << 3 | 2); Raw(to, bytes.Length); to.AddRange(bytes); }
        static void Raw(List<byte> to, long value) { ulong rest = unchecked((ulong)value); do { to.Add((byte)(rest & 127 | (rest > 127 ? 128u : 0))); rest >>= 7; } while (rest != 0); }
    }

    /// <summary>A white picture with a QR code in the middle; without a text it is only white.</summary>
    public static CameraFrame Picture(string? text, int width = 640, int height = 480)
    {
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)255);
        if (text is null) return new(pixels, width, height);
        var bits = new ZXing.QrCode.QRCodeWriter().encode(text, ZXing.BarcodeFormat.QR_CODE, height - 40, height - 40);
        int left = (width - bits.Width) / 2, top = (height - bits.Height) / 2;
        for (int y = 0; y < bits.Height; y++)
            for (int x = 0; x < bits.Width; x++)
                if (bits[x, y]) { int at = ((top + y) * width + left + x) * 4; pixels[at] = pixels[at + 1] = pixels[at + 2] = 0; }
        return new(pixels, width, height);
    }

    public static byte[] Grey(CameraFrame frame) => Enumerable.Range(0, frame.Width * frame.Height).Select(at => frame.Pixels[at * 4 + 1]).ToArray();

    /// <summary>A camera with drawn pictures: it shows one QR code until the next one is put before it.</summary>
    public sealed class Camera(Func<string?> text, Exception? failure = null) : ICamera
    {
        public int Reads, Cancelled, Closed;
        private string? drawn = "";
        private CameraFrame frame = Picture(null);

        public CameraFrame? Read()
        {
            Reads++;
            if (failure is not null) throw failure;
            Thread.Sleep(10);
            if (text() is var now && now != drawn) frame = Picture(drawn = now);
            return frame;
        }

        public void Cancel() => Cancelled++;
        public void Dispose() => Closed++;
    }

    /// <summary>A video without compression: 24 bits, rows from the bottom up, a red square in the top left corner.</summary>
    public static void WriteVideo(string path, string text, int frames = 20)
    {
        var picture = Picture(text);
        int width = picture.Width, height = picture.Height, row = width * 3;
        var frame = new byte[row * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                for (int c = 0; c < 3; c++)
                    frame[(height - 1 - y) * row + x * 3 + c] = x < 12 && y < 12 ? (byte)(c == 2 ? 255 : 0) : picture.Pixels[(y * width + x) * 4 + c];
        using var file = new BinaryWriter(File.Create(path));
        void Id(string id) => file.Write(Encoding.ASCII.GetBytes(id));
        void Numbers(params int[] values) { foreach (int value in values) file.Write(value); }
        int chunk = frame.Length + 8, movie = 4 + chunk * frames, stream = 4 + 64 + 48, header = 4 + 64 + 8 + stream;
        Id("RIFF"); Numbers(4 + 8 + header + 8 + movie + 8 + 16 * frames); Id("AVI ");
        Id("LIST"); Numbers(header); Id("hdrl");
        Id("avih"); Numbers(56, 33333, frame.Length * 30, 0, 0x10, frames, 0, 1, frame.Length, width, height, 0, 0, 0, 0);
        Id("LIST"); Numbers(stream); Id("strl");
        Id("strh"); Numbers(56); Id("vids"); Id("DIB "); Numbers(0, 0, 0, 1, 30, 0, frames, frame.Length, -1, 0); foreach (int side in new[] { 0, 0, width, height }) file.Write((short)side);
        Id("strf"); Numbers(40, 40, width, height, 1 | 24 << 16, 0, frame.Length, 0, 0, 0, 0);
        Id("LIST"); Numbers(movie); Id("movi");
        for (int i = 0; i < frames; i++) { Id("00db"); Numbers(frame.Length); file.Write(frame); }
        Id("idx1"); Numbers(16 * frames);
        for (int i = 0; i < frames; i++) { Id("00db"); Numbers(0x10, 4 + i * chunk, frame.Length); }
    }

    /// <summary>A download that breaks off in the middle.</summary>
    public sealed class Broken(byte[] start) : MemoryStream(start, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) =>
            await base.ReadAsync(buffer, cancel) is > 0 and var count ? count : throw new IOException("The connection was closed.");
    }

    /// <summary>A made-up library in a package: the store must treat it like the real ones.</summary>
    public static (CameraLibrary Library, byte[] Package) Package(string id, params (string Entry, byte[] Bytes)[] files)
    {
        var memory = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (entry, bytes) in files) using (var to = archive.CreateEntry(entry).Open()) to.Write(bytes);
        byte[] package = memory.ToArray();
        return (new(id, "1.0.0", package.Length, Convert.ToBase64String(System.Security.Cryptography.SHA512.HashData(package)),
            files.Select(file => new CameraLibraryFile(file.Entry, file.Bytes.Length, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Bytes)))).ToArray()), package);
    }
}
