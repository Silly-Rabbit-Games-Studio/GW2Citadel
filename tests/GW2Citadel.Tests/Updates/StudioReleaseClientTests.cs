using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using GW2Citadel.Updates;
using Xunit;

namespace GW2Citadel.Tests.Updates;

public sealed class StudioReleaseClientTests
{
    private const string Latest = "https://api.github.com/repos/Silly-Rabbit-Games-Studio/GW2Citadel/releases/latest";
    private const string FileName = "GW2Citadel-0.2.9.6-win-x64.zip";
    private const string Download = "https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v0.2.9.6/" + FileName;
    private const string AssetCdn = "https://release-assets.githubusercontent.com/github-production-release-asset/123/abc?sig=opaque";
    private static readonly byte[] Payload = [80, 75, 3, 4, 6, 7];
    private static StudioRelease Release => new(new Version(0, 2, 9, 6), new Uri(Download),
        Convert.ToHexString(SHA256.HashData(Payload)), Payload.Length);

    private static JsonObject Metadata() => new()
    {
        ["tag_name"] = "v0.2.9.6", ["draft"] = false, ["prerelease"] = false,
        ["assets"] = new JsonArray(new JsonObject
        {
            ["name"] = FileName, ["browser_download_url"] = Download,
            ["digest"] = "sha256:" + Release.Sha256, ["size"] = Payload.Length
        })
    };

    [Fact]
    public async Task LatestReleaseAndCdnDownloadUseOnlyCanonicalUrisAndReplaceVerifiedArchive()
    {
        using var client = new StudioReleaseClient(new Handler(uri => uri switch
        {
            Latest => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Metadata().ToJsonString()) },
            Download => Redirect(AssetCdn),
            AssetCdn => Binary(Payload),
            _ => throw new InvalidOperationException("Unexpected request")
        }));
        var release = await client.GetLatestAsync(default);
        Assert.Equal(Release, release);
        using var files = new Destination();
        await client.DownloadAsync(release!, files.Zip, default);
        Assert.Equal(Payload, await File.ReadAllBytesAsync(files.Zip));
        Assert.Single(files.Folder.EnumerateFiles());
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("prerelease")]
    [InlineData("missing-flag")]
    [InlineData("invalid-version")]
    [InlineData("wrong-tag")]
    [InlineData("wrong-name")]
    [InlineData("wrong-origin")]
    [InlineData("wrong-path")]
    [InlineData("missing-digest")]
    [InlineData("other-algorithm")]
    [InlineData("malformed-digest")]
    [InlineData("oversize")]
    [InlineData("zero-size")]
    [InlineData("duplicate")]
    public async Task IneligibleReleaseMetadataDoesNotProduceAnUpdate(string condition)
    {
        var data = Metadata();
        var asset = data["assets"]![0]!.AsObject();
        switch (condition)
        {
            case "draft": data["draft"] = true; break;
            case "prerelease": data["prerelease"] = true; break;
            case "missing-flag": data.Remove("draft"); break;
            case "invalid-version": data["tag_name"] = "v0.2.9"; break;
            case "wrong-tag": data["tag_name"] = "0.2.9.6"; break;
            case "wrong-name": asset["name"] = "GW2Citadel.zip"; break;
            case "wrong-origin": asset["browser_download_url"] = Download.Replace("github.com", "github.com.example"); break;
            case "wrong-path": asset["browser_download_url"] = Download.Replace("Silly-Rabbit-Games-Studio", "another-owner"); break;
            case "missing-digest": asset.Remove("digest"); break;
            case "other-algorithm": asset["digest"] = "sha1:" + Release.Sha256; break;
            case "malformed-digest": asset["digest"] = "sha256:" + new string('z', 64); break;
            case "oversize": asset["size"] = 32 * 1024 * 1024 + 1; break;
            case "zero-size": asset["size"] = 0; break;
            case "duplicate": data["assets"]!.AsArray().Add(asset.DeepClone()); break;
        }
        using var client = new StudioReleaseClient(new Handler(uri =>
        {
            Assert.Equal(Latest, uri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(data.ToJsonString()) };
        }));
        Assert.Null(await client.GetLatestAsync(default));
    }

    [Theory]
    [InlineData("https://github.com.evil.example/archive.zip")]
    [InlineData("https://untrusted.example/archive.zip")]
    [InlineData("http://release-assets.githubusercontent.com/download")]
    [InlineData("https://user@release-assets.githubusercontent.com/object")]
    [InlineData("https://release-assets.githubusercontent.com:8443/object")]
    public async Task UnsafeRedirectIsRejectedBeforeFollowingIt(string location)
    {
        using var client = new StudioReleaseClient(new Handler(uri =>
        {
            Assert.Equal(Download, uri);
            return Redirect(location);
        }));
        using var files = new Destination();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(Release, files.Zip, default));
        files.AssertPriorArchiveIntact();
    }

    [Fact]
    public async Task RedirectLoopsTerminateAndMetadataRedirectsAreNeverFollowed()
    {
        int requests = 0;
        using var client = new StudioReleaseClient(new Handler(_ => { requests++; return Redirect(AssetCdn); }));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetLatestAsync(default));
        Assert.Equal(1, requests);
        using var files = new Destination();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(Release, files.Zip, default));
        Assert.Equal(5, requests);
        files.AssertPriorArchiveIntact();
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("truncated")]
    [InlineData("excess-bytes")]
    [InlineData("header-size")]
    public async Task TamperedOrTruncatedStreamPreservesPriorDownload(string fault)
    {
        using var client = new StudioReleaseClient(new Handler(_ =>
        {
            byte[] bytes = fault switch
            {
                "hash" => [0, 0, 0, 0, 0, 0],
                "truncated" => Payload[..^1],
                "excess-bytes" => [.. Payload, 0],
                _ => Payload
            };
            var response = Binary(bytes);
            response.Content.Headers.ContentLength = fault == "header-size" ? Payload.Length + 1 : Payload.Length;
            return response;
        }));
        using var files = new Destination();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(Release, files.Zip, default));
        files.AssertPriorArchiveIntact();
    }

    [Fact]
    public async Task ForgedDirectArgumentsCannotTriggerRequests()
    {
        using var client = new StudioReleaseClient(new Handler(_ => throw new Exception("Unexpected HTTP request")));
        using var files = new Destination();
        foreach (var forged in new[]
        {
            Release with { Size = 0 }, Release with { Size = 33 * 1024 * 1024 },
            Release with { Version = new Version(0, 2, 9) }, Release with { Sha256 = "abc" },
            Release with { DownloadUri = new Uri(Download + "?redirect=1") },
            Release with { DownloadUri = new Uri(Download.Replace("0.2.9.6", "0.2.9.5")) }
        })
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(forged, files.Zip, default));
        files.AssertPriorArchiveIntact();
    }

    [Fact]
    public async Task CancellationDuringCopyPreservesPriorDownload()
    {
        using var stop = new CancellationTokenSource();
        using var client = new StudioReleaseClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StreamContent(new CancelOnRead(stop)) }));
        using var files = new Destination();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadAsync(Release, files.Zip, stop.Token));
        files.AssertPriorArchiveIntact();
    }

    private sealed class CancelOnRead(CancellationTokenSource stop) : MemoryStream(Payload)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            stop.Cancel();
            return base.ReadAsync(buffer, token);
        }
    }

    private static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(url) } };
    private static HttpResponseMessage Binary(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(respond(request.RequestUri!.OriginalString));
        }
    }

    private sealed class Destination : IDisposable
    {
        public DirectoryInfo Folder { get; } = Directory.CreateTempSubdirectory();
        public string Zip => Path.Combine(Folder.FullName, "previous.zip");
        public Destination() => File.WriteAllText(Zip, "previous");
        public void AssertPriorArchiveIntact()
        {
            Assert.Equal("previous", File.ReadAllText(Zip));
            Assert.Single(Folder.EnumerateFiles());
        }
        public void Dispose() => Folder.Delete(recursive: true);
    }
}
