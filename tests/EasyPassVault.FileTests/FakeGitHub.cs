using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using EasyPassVault.Core;

/// <summary>
/// A server on this computer that answers as GitHub does: the latest release is a redirect to its tag, a file of a release is a redirect to
/// another address. The tests never ask the real GitHub. Keys are made in memory for one run.
/// </summary>
internal sealed class FakeGitHub : IDisposable
{
    internal sealed record Answer(int Status, byte[]? Body = null, string? Location = null, long? ClaimedLength = null, int? CutAfter = null, bool NoLength = false, bool Stall = false, int DelayPerPart = 0);

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    public Dictionary<string, Answer> Pages { get; } = [];
    public List<string> Requests { get; } = [];
    public string Address { get; }
    public UpdateSource Source { get; }

    public FakeGitHub()
    {
        listener.Start();
        Address = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        // The same rule as for GitHub, "only this server", so that the refusal of other addresses is tested too.
        Source = new(new Uri(Address + "/fictional/vault"), address => address.AbsoluteUri.StartsWith(Address + "/", StringComparison.Ordinal));
        _ = Task.Run(async () =>
        {
            try { while (true) { var client = await listener.AcceptTcpClientAsync(stop.Token); _ = Task.Run(() => Serve(client)); } }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        });
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
            try
            {
                var stream = client.GetStream();
                while (true)
                {
                    var head = new StringBuilder();
                    var one = new byte[1];
                    while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) { if (await stream.ReadAsync(one, stop.Token) == 0) return; head.Append((char)one[0]); }
                    string request = head.ToString(), path = request.Split(' ')[1];
                    Answer answer;
                    lock (Requests) { Requests.Add(request); answer = Pages.GetValueOrDefault(path) ?? new(404); }
                    if (answer.Stall) { await Task.Delay(Timeout.Infinite, stop.Token); return; }
                    byte[] body = answer.Body ?? [];
                    string text = $"HTTP/1.1 {answer.Status} Answer\r\n" + (answer.Location is null ? "" : $"Location: {answer.Location}\r\n") +
                        (answer.NoLength ? "Connection: close\r\n" : $"Content-Length: {answer.ClaimedLength ?? body.Length}\r\n") + "\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(text), stop.Token);
                    int length = Math.Min(answer.CutAfter ?? body.Length, body.Length);
                    for (int start = 0; start < length; start += 65536)
                    {
                        await stream.WriteAsync(body.AsMemory(start, Math.Min(65536, length - start)), stop.Token);
                        if (answer.DelayPerPart > 0) await Task.Delay(answer.DelayPerPart, stop.Token);
                    }
                    if (answer.NoLength || length < (answer.ClaimedLength ?? body.Length)) return;
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
    }

    /// <summary>Puts a release on the server. Whatever is given instead of the right files makes it a wrong one.</summary>
    public void Publish(Version version, byte[]? manifest, byte[]? signature, byte[]? archive, Answer? archiveAnswer = null)
    {
        string tag = "/fictional/vault/releases/download/v" + version.ToString(3) + "/";
        Pages["/fictional/vault/releases/latest"] = new(302, Location: Address + "/fictional/vault/releases/tag/v" + version.ToString(3));
        void Put(string name, byte[]? body, Answer? answer = null)
        {
            if (body is null) { Pages.Remove(tag + name); return; }
            Pages[tag + name] = new(302, Location: $"{Address}/assets/{version}/{name}?token=fictional");
            Pages[$"/assets/{version}/{name}?token=fictional"] = answer is null ? new(200, body) : answer with { Body = answer.Body ?? body };
        }
        Put(UpdateManifest.FileName, manifest); Put(UpdateManifest.SignatureName, signature); Put(UpdateManifest.ArchiveName, archive, archiveAnswer);
    }

    public void Dispose() { stop.Cancel(); listener.Stop(); }
}

/// <summary>A release made of invented parts and signed with a key that lives only in memory.</summary>
internal sealed class FakeRelease
{
    public required byte[] Archive { get; init; }
    public required byte[] Program { get; init; }
    public required UpdateManifest Manifest { get; init; }
    public byte[] Bytes => Manifest.ToBytes();

    public static ECDsa NewKey() => ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public static string PublicOf(ECDsa key) => key.ExportSubjectPublicKeyInfoPem();
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// The small starter of the built program with another number in its description. It is never started: without the files
    /// around it, it could not run.
    /// </summary>
    public static byte[] ProgramOf(string version, int filler = 0)
    {
        byte[] bytes = File.ReadAllBytes(Path.GetFullPath("src/EasyPassVault.App/bin/Debug/net10.0-windows/win-x64/easy-pass-vault.exe"));
        string present = System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.GetFullPath("src/EasyPassVault.App/bin/Debug/net10.0-windows/win-x64/easy-pass-vault.exe")).ProductVersion!;
        if (present.Length != version.Length) throw new Exception($"The version for the test must be as long as {present}.");
        byte[] name = Encoding.Unicode.GetBytes("ProductVersion"), from = Encoding.Unicode.GetBytes(present), to = Encoding.Unicode.GetBytes(version);
        int at = bytes.AsSpan().LastIndexOf(name);
        at += bytes.AsSpan(at).IndexOf(from);
        to.CopyTo(bytes, at);
        // Bytes that cannot be compressed: the archive stays as large as the program. The same ones in every run.
        byte[] tail = new byte[filler];
        new Random(version[2]).NextBytes(tail);
        return [.. bytes, .. tail];
    }

    public static byte[] Zip(params (string Name, byte[] Body)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, body) in files) { using var entry = zip.CreateEntry(name).Open(); entry.Write(body); }
        return stream.ToArray();
    }

    public static (string, byte[])[] Texts(string mark) =>
    [
        ("LICENSE", Encoding.UTF8.GetBytes("license " + mark)), ("TRADEMARKS.md", Encoding.UTF8.GetBytes("names " + mark)), ("THIRD_PARTY_NOTICES.md", Encoding.UTF8.GetBytes("notices " + mark)),
        ("SOURCE.txt", Encoding.UTF8.GetBytes($"Easy Pass Vault {mark} - source code\n")), ("licenses/dotnet/LICENSE.txt", Encoding.UTF8.GetBytes("dotnet " + mark))
    ];

    public static UpdateManifest Describe(string version, byte[] archive, byte[] program, params VersionNotes[] notes) => new()
    { VersionText = version, Size = archive.Length, Hash = Hash(archive), ProgramSize = program.Length, ProgramHash = Hash(program), Notes = notes };

    public static VersionNotes Note(string version, params string[] changes) => new(version, changes.Select(text => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["ru"] = text, ["en"] = "Something new" }).ToArray());

    public static FakeRelease Make(string version, int filler = 300_000, params VersionNotes[] notes)
    {
        byte[] program = ProgramOf(version, filler), archive = Zip([(UpdateArchive.Program, program), .. Texts(version)]);
        return new() { Program = program, Archive = archive, Manifest = Describe(version, archive, program, notes) };
    }
}
