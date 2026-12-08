using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

[assembly: InternalsVisibleTo("GW2Citadel.Tests")]

namespace GW2Citadel.Updates;

public sealed record StudioRelease(Version Version, Uri DownloadUri, string Sha256, long Size);

public sealed class StudioReleaseClient : IDisposable
{
    private const string Repository = "Silly-Rabbit-Games-Studio/GW2Citadel";
    private const string LatestUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const long MaximumArchiveSize = 32L * 1024 * 1024;
    private readonly HttpClient _http;

    public StudioReleaseClient() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }

    internal StudioReleaseClient(HttpMessageHandler handler)
    {
        _http = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("GW2Citadel-Updater/1.0");
    }

    public async Task<StudioRelease?> GetLatestAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, deadline.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        byte[] json = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
        try
        {
            using var release = JsonDocument.Parse(json);
            var data = release.RootElement;
            if (data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !data.TryGetProperty("prerelease", out var pre) || pre.ValueKind != JsonValueKind.False ||
                !data.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;
            string? tag = StringProperty(data, "tag_name");
            if (tag is not ['v', ..] || !Version.TryParse(tag.AsSpan(1), out var version) ||
                version.Revision < 0 || tag != $"v{version}") return null;

            StudioRelease? found = null;
            foreach (var asset in assets.EnumerateArray())
            {
                if (StringProperty(asset, "name") != ArchiveName(version)) continue;
                string? digest = StringProperty(asset, "digest");
                if (found != null || digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                    !Uri.TryCreate(StringProperty(asset, "browser_download_url"), UriKind.Absolute, out var uri) ||
                    !asset.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
                    !size.TryGetInt64(out long length)) return null;
                found = new StudioRelease(version, uri, digest[7..], length);
                if (!ValidRelease(found)) return null;
            }
            return found;
        }
        catch (JsonException) { return null; }
    }

    private static string? StringProperty(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string ArchiveName(Version version) => $"GW2Citadel-{version}-win-x64.zip";

    private static bool ValidRelease(StudioRelease release)
    {
        if (release.Version is not { Revision: >= 0 } || release.Size is <= 0 or > MaximumArchiveSize ||
            release.Sha256 is not { Length: 64 } || release.DownloadUri is not { IsAbsoluteUri: true }) return false;
        foreach (char digit in release.Sha256)
            if (!char.IsAsciiHexDigit(digit)) return false;
        string url = $"https://github.com/{Repository}/releases/download/v{release.Version}/{ArchiveName(release.Version)}";
        return release.DownloadUri.OriginalString == url;
    }

    public async Task DownloadAsync(StudioRelease release, string targetZip, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (!ValidRelease(release)) throw new InvalidDataException("The studio release metadata is invalid.");
        ArgumentException.ThrowIfNullOrWhiteSpace(targetZip);
        string destination = Path.GetFullPath(targetZip);
        if (!string.Equals(Path.GetExtension(destination), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A ZIP destination is required.", nameof(targetZip));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        using var response = await OpenArchiveAsync(release.DownloadUri, deadline.Token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("The downloaded archive size does not match the release.");
        using var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.partial");
        bool created = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long written = 0;
                byte[] buffer = new byte[81920];
                int count;
                while ((count = await input.ReadAsync(buffer.AsMemory(), deadline.Token).ConfigureAwait(false)) != 0)
                {
                    written += count;
                    if (written > release.Size) throw new InvalidDataException("The archive exceeds its published size.");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
                }
                if (written != release.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(release.Sha256)))
                    throw new InvalidDataException("The archive failed the release size or SHA-256 check.");
                await output.FlushAsync(deadline.Token).ConfigureAwait(false);
            }
            deadline.Token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (created && File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private async Task<HttpResponseMessage> OpenArchiveAsync(Uri uri, CancellationToken token)
    {
        for (int redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                    HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                {
                    response.EnsureSuccessStatusCode();
                    throw new InvalidDataException("Expected a complete release archive.");
                }
                var next = response.Headers.Location;
                if (redirects >= 3 || next is not { IsAbsoluteUri: true } || next.Scheme != Uri.UriSchemeHttps ||
                    next.Port != 443 || next.UserInfo.Length != 0 || next.Fragment.Length != 0 ||
                    next.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException("The download did not redirect to an approved GitHub asset host.");
                uri = next;
            }
        }
    }

    public void Dispose() => _http.Dispose();
}
