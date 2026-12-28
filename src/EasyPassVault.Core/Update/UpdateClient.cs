using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace EasyPassVault.Core;

/// <summary>A newer version. Without a description it is known only by its number, and the program cannot install it by itself.</summary>
public sealed record UpdateOffer(Version Version, Uri Page, UpdateManifest? Manifest);

/// <summary>Where releases lie. The program knows only GitHub; the tests have a server of their own on this computer.</summary>
/// <param name="Repository">The page of the repository, without a slash at the end.</param>
/// <param name="Allowed">Whether an address may be asked. Checked for the first address and for every redirect.</param>
public sealed record UpdateSource(Uri Repository, Func<Uri, bool> Allowed)
{
    public static UpdateSource GitHub { get; } = new(new Uri("https://github.com/dmakhazen/easy-pass-vault"), IsGitHub);

    /// <summary>GitHub gives out files of releases from other names of its own. Only HTTPS, the usual port and no user name.</summary>
    public static bool IsGitHub(Uri address) => address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort && address.UserInfo.Length == 0 &&
        (address.IdnHost == "github.com" || address.IdnHost.EndsWith(".githubusercontent.com", StringComparison.Ordinal));

    public Uri Latest => new(Repository.AbsoluteUri + "/releases/latest");
    public Uri Page(Version version) => new(Repository.AbsoluteUri + "/releases/tag/" + UpdateVersion.Tag(version));
    public Uri Source(Version version) => new(Repository.AbsoluteUri + "/tree/" + UpdateVersion.Tag(version));
    public Uri File(Version version, string name) => new(Repository.AbsoluteUri + "/releases/download/" + UpdateVersion.Tag(version) + "/" + name);
}

/// <summary>
/// Asks GitHub for a newer version and downloads it. The requests are plain GETs of public pages: no account, no cookies, nothing about
/// the user, the computer, the installed version or the vault.
/// </summary>
public sealed class UpdateClient : IDisposable
{
    public const string UserAgent = "easy-pass-vault-updater";
    private const int MaxRedirects = 5;
    private readonly UpdateSource source;
    private readonly string publicKey;
    private readonly TimeSpan patience;
    private readonly HttpClient http;

    /// <param name="patience">How long to wait for an answer and for the next part of a file.</param>
    public UpdateClient(UpdateSource source, string publicKey, TimeSpan? patience = null)
    {
        (this.source, this.publicKey, this.patience) = (source, publicKey, patience ?? TimeSpan.FromSeconds(20));
        http = new HttpClient(new SocketsHttpHandler
        {
            // Redirects are followed here, so that every address is checked first.
            AllowAutoRedirect = false, UseCookies = false, Credentials = null, AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = this.patience, PooledConnectionLifetime = TimeSpan.FromMinutes(1), ActivityHeadersPropagator = null, MaxResponseHeadersLength = 64
        }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    /// <summary>The newer version, or null when the installed one is the last.</summary>
    public async Task<UpdateOffer?> Check(Version installed, CancellationToken cancel)
    {
        installed = UpdateVersion.Of(installed);
        // The page of the latest release answers with a redirect to its tag.
        Version version;
        using (var answer = await Ask(source.Latest, cancel).ConfigureAwait(false))
        {
            var target = IsRedirect(answer) ? Target(source.Latest, answer) : throw new UpdateException(UpdateProblem.BadAnswer);
            string start = source.Repository.AbsoluteUri + "/releases/tag/";
            version = target.AbsoluteUri.StartsWith(start, StringComparison.Ordinal) && UpdateVersion.ParseTag(target.AbsoluteUri[start.Length..]) is { } found
                ? found : throw new UpdateException(UpdateProblem.BadAnswer);
        }
        if (version <= installed) return null;
        if (publicKey.Length == 0) return new(version, source.Page(version), null);
        byte[] manifest = await Small(source.File(version, UpdateManifest.FileName), UpdateManifest.MaxBytes, cancel).ConfigureAwait(false);
        byte[] signature = await Small(source.File(version, UpdateManifest.SignatureName), UpdateManifest.MaxSignatureBytes, cancel).ConfigureAwait(false);
        return new(version, source.Page(version), UpdateManifest.Open(manifest, signature, publicKey, version, installed));
    }

    /// <summary>Writes the archive into the file and checks its size and hash. Not one byte over the signed size is taken.</summary>
    public async Task Download(UpdateManifest manifest, Stream file, Action<long>? progress, CancellationToken cancel)
    {
        using var answer = await Follow(source.File(manifest.Version, manifest.File), UpdateProblem.BadAnswer, cancel).ConfigureAwait(false);
        if (answer.Content.Headers.ContentLength is { } length && length != manifest.Size) throw new UpdateException(UpdateProblem.WrongFile);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long got = 0;
        await Read(answer, async part =>
        {
            got += part.Length;
            if (got > manifest.Size) throw new UpdateException(UpdateProblem.WrongFile);
            hash.AppendData(part.Span);
            try { await file.WriteAsync(part, cancel).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw UpdateException.OfDisk(ex); }
            progress?.Invoke(got);
        }, cancel).ConfigureAwait(false);
        if (got < manifest.Size) throw new UpdateException(UpdateProblem.Interrupted);
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != manifest.Hash) throw new UpdateException(UpdateProblem.WrongFile);
    }

    private async Task<byte[]> Small(Uri address, int limit, CancellationToken cancel)
    {
        using var answer = await Follow(address, UpdateProblem.NotSigned, cancel).ConfigureAwait(false);
        var bytes = new MemoryStream();
        await Read(answer, part =>
        {
            if (bytes.Length + part.Length > limit) throw new UpdateException(UpdateProblem.BadSignature);
            bytes.Write(part.Span);
            return ValueTask.CompletedTask;
        }, cancel).ConfigureAwait(false);
        return bytes.ToArray();
    }

    private async Task Read(HttpResponseMessage answer, Func<ReadOnlyMemory<byte>, ValueTask> take, CancellationToken cancel)
    {
        var buffer = new byte[128 * 1024];
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            waiting.CancelAfter(patience);
            using var stream = await answer.Content.ReadAsStreamAsync(waiting.Token).ConfigureAwait(false);
            while (true)
            {
                waiting.CancelAfter(patience);
                int count = await stream.ReadAsync(buffer, waiting.Token).ConfigureAwait(false);
                if (count == 0) return;
                await take(buffer.AsMemory(0, count)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !cancel.IsCancellationRequested)
        { throw new UpdateException(UpdateProblem.Interrupted, ex); }
    }

    /// <param name="missing">What it means that there is no such file.</param>
    private async Task<HttpResponseMessage> Follow(Uri address, UpdateProblem missing, CancellationToken cancel)
    {
        for (int step = 0; ; step++)
        {
            var answer = await Ask(address, cancel).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.OK) return answer;
            using (answer)
            {
                if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) throw new UpdateException(missing);
                if (!IsRedirect(answer) || step == MaxRedirects) throw new UpdateException(UpdateProblem.BadAnswer);
                address = Target(address, answer);
            }
        }
    }

    private static bool IsRedirect(HttpResponseMessage answer) => (int)answer.StatusCode is 301 or 302 or 303 or 307 or 308;
    private static Uri Target(Uri from, HttpResponseMessage answer) => answer.Headers.Location is { } location ? new Uri(from, location) : throw new UpdateException(UpdateProblem.BadAnswer);

    private async Task<HttpResponseMessage> Ask(Uri address, CancellationToken cancel)
    {
        if (!source.Allowed(address)) throw new UpdateException(UpdateProblem.BadAnswer);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        waiting.CancelAfter(patience);
        try { return await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, waiting.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or AuthenticationException || ex is OperationCanceledException && !cancel.IsCancellationRequested)
        { throw new UpdateException(UpdateProblem.NoConnection, ex); }
    }

    public void Dispose() => http.Dispose();
}
