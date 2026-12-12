using System.Security.Cryptography;
using GW2Citadel.Core;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class ArcDpsPatcherTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arcdps-patcher-test-" + Guid.NewGuid().ToString("N"));
    private string Game => Path.Combine(_root, "game");
    private string Staging => Path.Combine(_root, "staging");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    public ArcDpsPatcherTests()
    {
        Directory.CreateDirectory(Game);
        File.WriteAllBytes(Path.Combine(Game, "Gw2-64.exe"), new byte[] { 1 });
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static byte[] FakeX64Dll(byte marker)
    {
        var bytes = new byte[0x400];
        bytes[0] = (byte)'M'; bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3c);
        bytes[0x80] = (byte)'P'; bytes[0x81] = (byte)'E';
        BitConverter.GetBytes((ushort)0x8664).CopyTo(bytes, 0x84);
        bytes[0x300] = marker;
        return bytes;
    }

    private static string Md5(byte[] b) => Convert.ToHexString(MD5.HashData(b)).ToLowerInvariant();

    private ArcDpsPatcher Patcher(byte[] dll, string? sum = null, List<string>? calls = null) =>
        new((url, _) =>
        {
            calls?.Add(url);
            return Task.FromResult(url.EndsWith(".md5sum", StringComparison.Ordinal)
                ? System.Text.Encoding.ASCII.GetBytes((sum ?? Md5(dll)) + "  d3d11.dll\n")
                : dll);
        }, Staging);

    [Fact]
    public void ParsesTheOfficialChecksumFormat()
    {
        Assert.Equal("0123456789abcdef0123456789abcdef", ArcDpsPatcher.ParseMd5Sum("0123456789ABCDEF0123456789ABCDEF  d3d11.dll\n"));
        Assert.Null(ArcDpsPatcher.ParseMd5Sum("<html>not found</html>"));
        Assert.Null(ArcDpsPatcher.ParseMd5Sum(""));
    }

    [Fact]
    public async Task DoesNothingWhenArcDpsIsCurrentOrNotWanted()
    {
        byte[] current = FakeX64Dll(1);
        var calls = new List<string>();
        Assert.False(await Patcher(current, calls: calls).StageIfNewerAsync(Game, installIfMissing: false, default));
        Assert.Empty(calls);

        File.WriteAllBytes(Path.Combine(Game, "d3d11.dll"), current);
        Assert.False(await Patcher(current, calls: calls).StageIfNewerAsync(Game, installIfMissing: false, default));
        Assert.Single(calls);
        Assert.Null(Patcher(current).ApplyStaged(Game, () => false, Now));
    }

    [Fact]
    public async Task StagesThenSwapsInANewBuildOnlyWhileTheGameIsClosed()
    {
        File.WriteAllBytes(Path.Combine(Game, "d3d11.dll"), FakeX64Dll(1));
        byte[] newer = FakeX64Dll(2);
        ArcDpsPatcher patcher = Patcher(newer);

        Assert.True(await patcher.StageIfNewerAsync(Game, installIfMissing: false, default));
        Assert.Null(patcher.ApplyStaged(Game, () => true, Now));
        Assert.Equal(FakeX64Dll(1), File.ReadAllBytes(Path.Combine(Game, "d3d11.dll")));

        string? backup = patcher.ApplyStaged(Game, () => false, Now);
        Assert.EndsWith("d3d11.dll.citadel-backup-20261212-080000", backup);
        Assert.Equal(newer, File.ReadAllBytes(Path.Combine(Game, "d3d11.dll")));
        Assert.Equal(FakeX64Dll(1), File.ReadAllBytes(backup!));
        Assert.Null(patcher.ApplyStaged(Game, () => false, Now));
    }

    [Fact]
    public async Task InstallsWhenMissingIfAsked()
    {
        byte[] dll = FakeX64Dll(3);
        ArcDpsPatcher patcher = Patcher(dll);
        Assert.True(await patcher.StageIfNewerAsync(Game, installIfMissing: true, default));
        Assert.Equal(string.Empty, patcher.ApplyStaged(Game, () => false, Now));
        Assert.Equal(dll, File.ReadAllBytes(Path.Combine(Game, "d3d11.dll")));
    }

    [Fact]
    public async Task RejectsADownloadThatDoesNotMatchTheChecksumOrIsNotADll()
    {
        File.WriteAllBytes(Path.Combine(Game, "d3d11.dll"), FakeX64Dll(1));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Patcher(FakeX64Dll(2), sum: new string('a', 32)).StageIfNewerAsync(Game, false, default));

        byte[] notDll = new byte[0x400];
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Patcher(notDll).StageIfNewerAsync(Game, false, default));
        Assert.False(Directory.Exists(Staging) && Directory.GetFiles(Staging).Any(f => f.EndsWith("d3d11.dll", StringComparison.Ordinal)));
    }
}
