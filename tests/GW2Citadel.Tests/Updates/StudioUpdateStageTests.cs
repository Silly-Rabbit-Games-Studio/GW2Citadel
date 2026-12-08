using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using GW2Citadel.Updates;
using Xunit;

namespace GW2Citadel.Tests.Updates;

public sealed class StudioUpdateStageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "citadel-stage-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly string[] FileNames = {
        "GW2Citadel.exe", "GW2Citadel.dll", "GW2Citadel.Protocol.dll", "GW2Citadel.Ocr.dll",
        "GW2Citadel.deps.json", "GW2Citadel.runtimeconfig.json", "GW2Citadel-Self-Repair.ps1",
        "trust/patcher2-signing-public.cer"
    };
    private static string RuntimeFile(string name) => Path.Combine(AppContext.BaseDirectory, name);
    private static Version AppVersion => Version.Parse(FileVersionInfo.GetVersionInfo(RuntimeFile("GW2Citadel.exe")).FileVersion!);

    private static byte[] BuildZip(Action<ZipArchive>? change = null)
    {
        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            foreach (var name in FileNames)
                archive.CreateEntryFromFile(RuntimeFile(name), name, CompressionLevel.Fastest);
            change?.Invoke(archive);
        }
        return bytes.ToArray();
    }

    private static StudioRelease Offer(byte[] zip) => new(AppVersion,
        new Uri($"https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v{AppVersion}/GW2Citadel-{AppVersion}-win-x64.zip"),
        Convert.ToHexString(SHA256.HashData(zip)), zip.LongLength);
    private static Func<string, CancellationToken, Task> Download(byte[] zip) => (path, ct) => File.WriteAllBytesAsync(path, zip, ct);
    private static Task Offline(string path, CancellationToken token) => throw new InvalidOperationException("Unexpected download.");

    [Fact]
    public async Task PublishesACompleteVerifiedStageAndReusesItOffline()
    {
        var zip = BuildZip();
        var stage = new StudioUpdateStage(_root);
        string exe = await stage.StageAsync(Offer(zip), Download(zip), default);
        string folder = Path.GetDirectoryName(exe)!;
        Assert.True(Path.IsPathFullyQualified(exe));
        foreach (var file in FileNames) Assert.Equal(File.ReadAllBytes(RuntimeFile(file)), File.ReadAllBytes(Path.Combine(folder, file)));
        Assert.Equal(exe, await stage.StageAsync(Offer(zip), Offline, default));
    }

    [Fact]
    public async Task ModifiedFileAndInjectedSidecarCauseNewIndependentStages()
    {
        var zip = BuildZip();
        var stage = new StudioUpdateStage(_root);
        var offer = Offer(zip);
        var first = Path.GetDirectoryName(await stage.StageAsync(offer, Download(zip), default))!;
        string dll = Path.Combine(first, "GW2Citadel.Ocr.dll");
        var tampered = File.ReadAllBytes(dll);
        tampered[^1] ^= 1; // Same file length.
        File.WriteAllBytes(dll, tampered);
        var second = Path.GetDirectoryName(await stage.StageAsync(offer, Offline, default))!;
        Assert.NotEqual(first, second);
        Assert.Equal(tampered, File.ReadAllBytes(dll));
        Assert.Equal(File.ReadAllBytes(RuntimeFile("GW2Citadel.Ocr.dll")), File.ReadAllBytes(Path.Combine(second, "GW2Citadel.Ocr.dll")));
        File.WriteAllText(Path.Combine(second, "addon.dll"), "foreign");
        var third = Path.GetDirectoryName(await stage.StageAsync(offer, Offline, default))!;
        Assert.NotEqual(second, third);
        Assert.False(File.Exists(Path.Combine(third, "addon.dll")));
        Assert.True(File.Exists(Path.Combine(second, "addon.dll")));
    }

    [Fact]
    public async Task CorruptedCachedArchiveIsDownloadedAgainBeforeTrustingAStagedExe()
    {
        var zip = BuildZip();
        var stage = new StudioUpdateStage(_root);
        var offer = Offer(zip);
        var first = await stage.StageAsync(offer, Download(zip), default);
        var cached = Assert.Single(Directory.GetFiles(_root, "*.zip"));
        var corrupt = zip.ToArray();
        corrupt[^1] ^= 1;
        File.WriteAllBytes(cached, corrupt);
        await Assert.ThrowsAsync<InvalidDataException>(() => stage.StageAsync(offer, Download(corrupt), default));
        Assert.Equal(first, await stage.StageAsync(offer, Download(zip), default));
        Assert.Equal(zip, File.ReadAllBytes(cached));
    }

    [Theory]
    [InlineData("../outside.exe")]
    [InlineData("C:/stage/owned.exe")]
    [InlineData("/owned.exe")]
    [InlineData("docs\\personal-meter.md")]
    [InlineData("GW2Citadel.exe:extra")]
    [InlineData("GW2Citadel.exe")]
    [InlineData("gw2citadel.exe")]
    [InlineData("d3d11.dll")]
    public async Task RejectsUnsafeUnexpectedOrDuplicateNames(string path)
    {
        var zip = BuildZip(z => { using var entry = z.CreateEntry(path).Open(); entry.WriteByte(1); });
        await Assert.ThrowsAsync<InvalidDataException>(() => new StudioUpdateStage(_root).StageAsync(Offer(zip), Download(zip), default));
        Assert.Empty(Directory.GetDirectories(_root));
    }

    [Theory]
    [InlineData(0x400)] // Windows reparse point
    [InlineData(unchecked((int)0xA1FF0000))] // Unix symlink
    [InlineData(0x10000000)] // FIFO
    public async Task RejectsSpecialZipEntries(int attributes)
    {
        var zip = BuildZip(z => z.GetEntry("GW2Citadel.dll")!.ExternalAttributes = attributes);
        await Assert.ThrowsAsync<InvalidDataException>(() => new StudioUpdateStage(_root).StageAsync(Offer(zip), Download(zip), default));
    }

    [Fact]
    public async Task RejectsOversizedExpandedEntryInsideSmallZip()
    {
        var zip = BuildZip(z =>
        {
            using var contents = z.CreateEntry("README.md", CompressionLevel.Optimal).Open();
            var block = new byte[1024 * 1024];
            for (int i = 0; i < 32; i++) contents.Write(block);
            contents.WriteByte(0);
        });
        Assert.True(zip.Length < 2 * 1024 * 1024);
        await Assert.ThrowsAsync<InvalidDataException>(() => new StudioUpdateStage(_root).StageAsync(Offer(zip), Download(zip), default));
        Assert.Empty(Directory.GetDirectories(_root));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("trust")]
    [InlineData("version")]
    [InlineData("size")]
    public async Task RejectsIncompleteWrongTrustWrongVersionOrWrongSize(string change)
    {
        var zip = BuildZip(z =>
        {
            if (change == "missing") z.GetEntry("GW2Citadel.Ocr.dll")!.Delete();
            if (change == "trust")
            {
                using var certificate = z.GetEntry("trust/patcher2-signing-public.cer")!.Open();
                certificate.WriteByte(0);
            }
        });
        var offer = Offer(zip);
        if (change == "version") offer = offer with { Version = new Version(8, 7, 6, 5) };
        if (change == "size") offer = offer with { Size = offer.Size + 1 };
        await Assert.ThrowsAsync<InvalidDataException>(() => new StudioUpdateStage(_root).StageAsync(offer, Download(zip), default));
        Assert.Empty(Directory.GetDirectories(_root));
    }

    [Fact]
    public async Task ConcurrentRequestsDownloadOnceAndReturnTheSameStage()
    {
        var zip = BuildZip();
        var offer = Offer(zip);
        int calls = 0;
        async Task DownloadOnce(string path, CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(100, token);
            await File.WriteAllBytesAsync(path, zip, token);
        }
        var stages = await Task.WhenAll(
            new StudioUpdateStage(_root).StageAsync(offer, DownloadOnce, default),
            new StudioUpdateStage(_root).StageAsync(offer, DownloadOnce, default));
        Assert.Equal(1, calls);
        Assert.Equal(stages[0], stages[1]);
    }

    [Fact]
    public async Task CancelledDownloadCanRetryWithoutPublishingPartialStage()
    {
        var zip = BuildZip();
        var offer = Offer(zip);
        var stage = new StudioUpdateStage(_root);
        using var cancellation = new CancellationTokenSource();
        async Task Interrupt(string path, CancellationToken token)
        {
            await File.WriteAllBytesAsync(path, [0, 1], token);
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stage.StageAsync(offer, Interrupt, cancellation.Token));
        Assert.Empty(Directory.GetFiles(_root, "*.zip"));
        Assert.Empty(Directory.GetDirectories(_root));
        Assert.True(File.Exists(await stage.StageAsync(offer, Download(zip), default)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
