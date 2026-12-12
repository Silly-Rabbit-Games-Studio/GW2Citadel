using System.Linq;
using GW2Citadel.Core;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class CitadelPluginTests : IDisposable
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "citadel-plugin-test-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 7, 30, 0, TimeSpan.Zero);

    public CitadelPluginTests()
    {
        Directory.CreateDirectory(_game);
        File.WriteAllBytes(Path.Combine(_game, "Gw2-64.exe"), new byte[] { 1 });
    }

    public void Dispose()
    {
        try { Directory.Delete(_game, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void AppCarriesTheBuiltInPlugin()
    {
        byte[]? plugin = CitadelPlugin.ReadBundled();
        Assert.NotNull(plugin);
        Assert.True(plugin!.Length > 1024);
        Assert.Equal((byte)'M', plugin[0]);
        Assert.Equal((byte)'Z', plugin[1]);
    }

    [Fact]
    public void ReportsMissingGameArcDpsAndPluginState()
    {
        byte[] bundled = { 7, 7, 7 };
        Assert.Equal(CitadelPluginState.GameNotFound, CitadelPlugin.Check(Path.Combine(_game, "nope"), bundled).Plugin);

        CitadelPluginStatus empty = CitadelPlugin.Check(_game, bundled);
        Assert.False(empty.ArcDpsFound);
        Assert.Equal(CitadelPluginState.NotInstalled, empty.Plugin);

        File.WriteAllBytes(Path.Combine(_game, "d3d11.dll"), new byte[] { 2 });
        File.WriteAllBytes(Path.Combine(_game, CitadelPlugin.FileName), new byte[] { 9 });
        CitadelPluginStatus old = CitadelPlugin.Check(_game, bundled);
        Assert.True(old.ArcDpsFound);
        Assert.Equal(CitadelPluginState.DifferentVersion, old.Plugin);
    }

    [Fact]
    public void InstallsFreshThenUpdatesWithABackupAndSkipsIdenticalCopies()
    {
        string target = Path.Combine(_game, CitadelPlugin.FileName);

        Assert.Null(CitadelPlugin.Install(_game, new byte[] { 1, 2 }, () => false, Now));
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(target));

        string? backup = CitadelPlugin.Install(_game, new byte[] { 3, 4 }, () => false, Now);
        Assert.NotNull(backup);
        Assert.EndsWith(".citadel-backup-20261212-073000", backup);
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(backup!));
        Assert.Equal(new byte[] { 3, 4 }, File.ReadAllBytes(target));

        Assert.Null(CitadelPlugin.Install(_game, new byte[] { 3, 4 }, () => false, Now.AddMinutes(1)));
        Assert.Equal(CitadelPluginState.UpToDate, CitadelPlugin.Check(_game, new byte[] { 3, 4 }).Plugin);
        Assert.Empty(Directory.GetFiles(_game, "*.citadel-new"));
    }

    [Fact]
    public void UpdatesWhileTheGameIsRunningAndHasThePluginOpen()
    {
        string target = Path.Combine(_game, CitadelPlugin.FileName);
        File.WriteAllBytes(target, new byte[] { 4 });
        // A loaded DLL can be renamed but not overwritten; this handle behaves the same way.
        using (var loaded = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            string? backup = CitadelPlugin.Install(_game, new byte[] { 5 }, () => true, Now);

            Assert.NotNull(backup);
            Assert.Equal(new byte[] { 5 }, File.ReadAllBytes(target));
            Assert.Equal(4, loaded.ReadByte()); // the game keeps its old copy until it restarts
        }
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(Directory.GetFiles(_game, "*.citadel-backup-*").Single()));
        Assert.Empty(Directory.GetFiles(_game, "*.citadel-new"));
    }

    [Fact]
    public void AutoUpdateReplacesAnInstalledOutdatedPluginEvenWhileTheGameRuns()
    {
        string target = Path.Combine(_game, CitadelPlugin.FileName);
        Assert.False(CitadelPlugin.TryAutoUpdate(_game, new byte[] { 5 }, () => false, Now));
        Assert.False(File.Exists(target));

        File.WriteAllBytes(target, new byte[] { 4 });
        Assert.True(CitadelPlugin.TryAutoUpdate(_game, new byte[] { 5 }, () => true, Now));
        Assert.Equal(new byte[] { 5 }, File.ReadAllBytes(target));

        Assert.True(CitadelPlugin.TryAutoUpdate(_game, new byte[] { 6 }, () => false, Now.AddMinutes(1)));
        Assert.Equal(new byte[] { 6 }, File.ReadAllBytes(target));
        Assert.False(CitadelPlugin.TryAutoUpdate(_game, new byte[] { 6 }, () => false, Now));
        Assert.False(CitadelPlugin.TryAutoUpdate(null, new byte[] { 6 }, () => false, Now));
    }
}
