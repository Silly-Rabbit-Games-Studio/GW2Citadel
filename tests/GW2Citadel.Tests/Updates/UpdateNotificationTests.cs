using System;
using System.IO;
using GW2Citadel.Updates;
using Xunit;

namespace GW2Citadel.Tests.Updates;

public sealed class UpdateNotificationTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "gw2citadel-notification-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void OfficialArcDpsUpdateAlwaysRequiresConfirmation()
    {
        UpdateNotification notice = UpdateNotification.ForOfficialArcDps("20260811");

        Assert.Equal(UpdateNotificationKind.Verified, notice.Kind);
        Assert.True(notice.RequiresConfirmation);
        Assert.Equal("Install verified arcDPS update", notice.ActionLabel);
    }

    [Fact]
    public void UnknownBuildKeepsSafeFeaturesAvailableInTheStatusMessage()
    {
        UpdateNotification notice = UpdateNotification.ForCompatibility(
            CompatibilityDecision.ForUnknownBuild(170001));

        Assert.Equal(UpdateNotificationKind.CompatibilityPending, notice.Kind);
        Assert.Equal(
            "GW2 update detected - combat temporarily paused; maps and API remain available.",
            notice.Message);
        Assert.False(notice.RequiresConfirmation);
    }

    [Fact]
    public void OfficialArcDpsAuthorizationIsBoundToTheExactPendingPlan()
    {
        Directory.CreateDirectory(_root);
        string planPath = Path.Combine(_root, "pending-update.json");
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"arcDPS\"}]}");
        var confirmation = new OfficialArcDpsConfirmation(planPath);

        Assert.False(confirmation.IsAuthorized());

        confirmation.Authorize();

        Assert.True(confirmation.IsAuthorized());
        File.AppendAllText(planPath, " ");
        Assert.False(confirmation.IsAuthorized());
    }

    [Fact]
    public void PendingPlanWithoutOfficialArcDpsDoesNotRequireOfficialConfirmation()
    {
        Directory.CreateDirectory(_root);
        string planPath = Path.Combine(_root, "pending-update.json");
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"owned extension\"}]}");
        var confirmation = new OfficialArcDpsConfirmation(planPath);

        Assert.False(confirmation.RequiresAuthorization);
        Assert.True(confirmation.CanInstallPendingUpdate);
    }

    [Fact]
    public void ShutdownInstallerCannotReplaceOfficialArcDpsBeforeExplicitConfirmation()
    {
        Directory.CreateDirectory(_root);
        string planPath = Path.Combine(_root, "pending-update.json");
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"arcDPS\"}]}");
        var inner = new RecordingInstaller();
        var installer = new ConfirmationGatedPendingInstallerLauncher(
            inner,
            new OfficialArcDpsConfirmation(planPath));

        installer.Launch();
        Assert.Equal(0, inner.LaunchCount);

        new OfficialArcDpsConfirmation(planPath).Authorize();
        installer.Launch();
        Assert.Equal(1, inner.LaunchCount);
    }

    [Fact]
    public void MonitorUsesDurableUpdaterArtifactsForVerifiedAndInstalledTransitions()
    {
        Directory.CreateDirectory(_root);
        string pendingPlan = Path.Combine(_root, "pending-update.json");
        string arcState = Path.Combine(_root, "arc-observation-state.json");
        File.WriteAllText(
            pendingPlan,
            "{\"providerEntries\":[{\"name\":\"arcDPS\"}],\"arcObservation\":{\"version\":\"20260811\"}}");
        File.WriteAllText(
            arcState,
            "{\"schemaVersion\":1,\"version\":\"20260811\",\"md5\":\"abc\",\"sha256\":\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\",\"status\":\"Staged\"}");
        var monitor = new UpdateNotificationMonitor(_root, () => CompatibleDecision());

        UpdateNotification verified = monitor.Current;

        Assert.Equal(UpdateNotificationKind.Verified, verified.Kind);
        Assert.True(verified.RequiresConfirmation);

        File.Delete(pendingPlan);
        File.WriteAllText(pendingPlan + ".consumed.json", "{}");
        File.WriteAllText(
            arcState,
            "{\"schemaVersion\":1,\"version\":\"20260811\",\"md5\":\"abc\",\"sha256\":\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\",\"status\":\"Installed\"}");

        Assert.Equal(UpdateNotificationKind.Installed, monitor.Current.Kind);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static CompatibilityDecision CompatibleDecision()
    {
        var checkedAt = new DateTimeOffset(2026, 8, 11, 15, 0, 0, TimeSpan.Zero);
        ComponentDecision Compatible(string observed, string required) =>
            new(ComponentState.Compatible, "Verified compatibility evidence.", observed, required, checkedAt, CanRun: true);
        return new CompatibilityDecision(
            Compatible("170001", "170001"),
            Compatible("20260811", "20260811"),
            Compatible("0.2.0-preview.13", "0.2.0-preview.13"),
            Compatible("2", "2"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"));
    }

    private sealed class RecordingInstaller : IPendingInstallerLauncher
    {
        public int LaunchCount { get; private set; }
        public void Launch() => LaunchCount++;
    }
}
