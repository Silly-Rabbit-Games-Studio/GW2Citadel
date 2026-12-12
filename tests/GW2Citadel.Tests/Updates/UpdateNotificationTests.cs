using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Tasks;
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
    public void OnlyTheAllGoodCompatibilityNoticeCountsAsCombatReady()
    {
        Assert.True(GW2Citadel.UpdateStatusWindow.IsCombatReady(
            UpdateNotification.ForCompatibility(CompatibleDecision())));
        Assert.False(GW2Citadel.UpdateStatusWindow.IsCombatReady(
            UpdateNotification.ForCompatibility(CompatibilityDecision.ForUnknownBuild(170001))));
        Assert.False(GW2Citadel.UpdateStatusWindow.IsCombatReady(
            UpdateNotification.ForOfficialArcDps("20260811")));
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
    public void CompatibilityWarningDoesNotHideIndependentVerifiedArcDpsAction()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "pending-update.json"),
            "{\"providerEntries\":[{\"name\":\"arcDPS\"}],\"arcObservation\":{\"version\":\"20260812\"}}");
        var monitor = new UpdateNotificationMonitor(
            _root,
            () => CompatibilityDecision.ForUnknownBuild(170002));

        Assert.Equal(UpdateNotificationKind.Verified, monitor.Current.Kind);
        UpdateNotification action = Assert.IsType<UpdateNotification>(monitor.CurrentPlanAction);
        Assert.Equal(UpdateNotificationKind.Verified, action.Kind);
        Assert.True(action.RequiresConfirmation);
        Assert.Equal(UpdateNotification.OfficialArcDpsActionLabel, action.ActionLabel);
    }

    [Fact]
    public void OfficialArcDpsAuthorizationLivesOnlyInTheConfirmingProcessAndExactPlan()
    {
        Directory.CreateDirectory(_root);
        string planPath = Path.Combine(_root, "pending-update.json");
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"arcDPS\"}]}");
        var confirmation = new OfficialArcDpsConfirmation(planPath);

        Assert.False(confirmation.IsAuthorized());

        confirmation.Authorize();

        Assert.True(confirmation.IsAuthorized());
        Assert.False(new OfficialArcDpsConfirmation(planPath).IsAuthorized());
        Assert.Empty(Directory.GetFiles(_root, "*confirmation*", SearchOption.AllDirectories));
        File.AppendAllText(planPath, " ");
        Assert.False(confirmation.IsAuthorized());
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"arcDPS\"}]}");
        Assert.False(confirmation.IsAuthorized());
    }

    [Fact]
    public void EveryHandshakeAttemptConsumesTheInMemoryAuthorization()
    {
        Directory.CreateDirectory(_root);
        string planPath = Path.Combine(_root, "pending-update.json");
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"arcDPS\"}]}");
        var confirmation = new OfficialArcDpsConfirmation(planPath);

        confirmation.Authorize();
        string planSha256 = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(planPath)));

        Assert.True(confirmation.TryConsumeForHandshake(planSha256, "challenge-1", out LiveArcDpsAuthorization? first));
        Assert.NotNull(first);
        Assert.Equal(64, first!.Nonce.Length);
        Assert.False(confirmation.TryConsumeForHandshake(planSha256, "challenge-2", out _));

        confirmation.Authorize();
        Assert.True(confirmation.TryConsumeForHandshake(planSha256, "challenge-3", out LiveArcDpsAuthorization? second));
        Assert.NotEqual(first.Nonce, second!.Nonce);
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
        var confirmation = new OfficialArcDpsConfirmation(planPath);
        var installer = new ConfirmationGatedPendingInstallerLauncher(
            inner,
            confirmation);

        installer.Launch();
        Assert.Equal(0, inner.LaunchCount);

        confirmation.Authorize();
        installer.Launch();
        Assert.Equal(1, inner.LaunchCount);
        Assert.Same(confirmation, inner.Confirmation);
    }

    [Fact]
    public async Task AppPipeRejectsAConnectedClientThatIsNotTheLaunchedHelper()
    {
        string pipeName = "GW2Citadel.UpdateConsent.Test." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using var impostor = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        Task accept = server.WaitForConnectionAsync();
        await impostor.ConnectAsync(5000);
        await accept;

        Assert.Throws<UnauthorizedAccessException>(() =>
            PowerShellPendingInstallerLauncher.AssertConnectedClientIsLaunchedHelper(
                server,
                expectedHelperProcessId: Environment.ProcessId + 1000));
    }

    [Fact]
    public void LiveLauncherKeepsParentAliveThroughChallengeAndSpentAcknowledgement()
    {
        Directory.CreateDirectory(_root);
        string planPath = Path.Combine(_root, "pending-update.json");
        string markerPath = Path.Combine(_root, "handshake-complete.txt");
        string donePath = Path.Combine(_root, "helper-exited.txt");
        File.WriteAllText(planPath, "{\"providerEntries\":[{\"name\":\"arcDPS\"}]}");
        string quotedPlan = planPath.Replace("'", "''", StringComparison.Ordinal);
        string quotedMarker = markerPath.Replace("'", "''", StringComparison.Ordinal);
        string quotedDone = donePath.Replace("'", "''", StringComparison.Ordinal);
        string logPath = Path.Combine(_root, "helper-log.txt");
        string quotedLog = logPath.Replace("'", "''", StringComparison.Ordinal);
        File.WriteAllText(
            Path.Combine(_root, "GW2Citadel-Self-Repair.ps1"),
            $$"""
            param([switch]$InstallPendingUpdate,[string]$CurrentVersion,[string]$InstallRoot,[int]$WaitForProcessId,[string]$ArcDpsConsentPipeName)
            trap { Add-Content -LiteralPath '{{quotedLog}}' -Value ('ERROR: ' + $_ + ' @ ' + $_.InvocationInfo.PositionMessage); break }
            Add-Content -LiteralPath '{{quotedLog}}' -Value ('started ' + $PSVersionTable.PSVersion)
            $parent = Get-Process -Id $WaitForProcessId -ErrorAction Stop
            $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', $ArcDpsConsentPipeName, [IO.Pipes.PipeDirection]::InOut)
            $pipe.Connect(10000)
            $reader = [IO.StreamReader]::new($pipe, [Text.UTF8Encoding]::new($false), $false, 1024, $true)
            $writer = [IO.StreamWriter]::new($pipe, [Text.UTF8Encoding]::new($false), 1024, $true)
            $writer.AutoFlush = $true
            Add-Content -LiteralPath '{{quotedLog}}' -Value 'connected'
            $writer.WriteLine((@{ PlanSha256 = (Get-FileHash -LiteralPath '{{quotedPlan}}' -Algorithm SHA256).Hash; Challenge = ('C' * 64) } | ConvertTo-Json -Compress))
            Add-Content -LiteralPath '{{quotedLog}}' -Value 'challenge sent'
            $response = $reader.ReadLine() | ConvertFrom-Json
            Set-Content -LiteralPath '{{quotedMarker}}' -Value ($parent.Id.ToString() + ':' + $PID.ToString() + ':' + [string]$response.Nonce)
            $writer.WriteLine((@{ Consumed = $true; Nonce = [string]$response.Nonce } | ConvertTo-Json -Compress))
            $writer.Dispose(); $reader.Dispose(); $pipe.Dispose()
            Set-Location ([IO.Path]::GetTempPath())
            Set-Content -LiteralPath '{{quotedDone}}' -Value 'done'
            Start-Sleep -Milliseconds 500
            """);
        var confirmation = new OfficialArcDpsConfirmation(planPath);
        confirmation.Authorize();
        var launcher = new PowerShellPendingInstallerLauncher(_root, Environment.ProcessId, "0.2.5");

        try
        {
            launcher.Launch(confirmation);
        }
        catch (Exception ex)
        {
            string log = File.Exists(logPath) ? File.ReadAllText(logPath) : "(helper wrote no log)";
            throw new Xunit.Sdk.XunitException("Launch failed: " + ex.GetType().Name + ": " + ex.Message + "\nHelper log:\n" + log);
        }

        Assert.False(confirmation.IsAuthorized());
        string marker = File.ReadAllText(markerPath);
        Assert.StartsWith(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":", marker);
        string[] markerParts = marker.Trim().Split(':');
        Assert.Equal(64, markerParts[2].Length);
        Assert.True(System.Threading.SpinWait.SpinUntil(() => File.Exists(donePath), TimeSpan.FromSeconds(5)));
        using Process helper = Process.GetProcessById(int.Parse(markerParts[1], System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(helper.WaitForExit(5000));
    }

    [Fact]
    public void HelperDoesNotInheritPowerShell7ModulePath()
    {
        var start = new System.Diagnostics.ProcessStartInfo("powershell.exe");
        start.Environment["PSModulePath"] = @"C:\Program Files\PowerShell\7\Modules";

        PowerShellUpdateCheckRunner.UseWindowsPowerShellModules(start);

        Assert.False(start.Environment.ContainsKey("PSModulePath"));
    }

    [Fact]
    public void NotificationIdentityIncludesAllVisibleAndActionFields()
    {
        UpdateNotification first = UpdateNotification.ForActionRequired("First action");
        UpdateNotification second = UpdateNotification.ForActionRequired("Second action");

        Assert.NotEqual(first.Identity, second.Identity);
        Assert.True(UpdateNotificationTransition.ShouldToast(first, second));
        Assert.False(UpdateNotificationTransition.ShouldToast(second, second with { }));
    }

    [Fact]
    public void MonitorReadsAndAcknowledgesDurableUpdateResult()
    {
        Directory.CreateDirectory(_root);
        string resultPath = Path.Combine(_root, "last-update-result.json");
        File.WriteAllText(
            resultPath,
            "{\"schemaVersion\":1,\"id\":\"result-1\",\"kind\":\"RolledBack\",\"title\":\"Update rolled back\",\"message\":\"Prior files restored.\",\"occurredUtc\":\"2026-08-11T20:00:00Z\",\"acknowledged\":false}");
        var monitor = new UpdateNotificationMonitor(_root, () => CompatibleDecision());

        UpdateNotification notice = monitor.CurrentResult!;
        Assert.Equal(UpdateNotificationKind.RolledBack, notice.Kind);
        Assert.Equal("Prior files restored.", notice.Message);

        monitor.AcknowledgeCurrentResult();

        Assert.Equal(UpdateNotificationKind.Verified, monitor.Current.Kind);
        Assert.True(File.Exists(resultPath));
        using JsonDocument result = JsonDocument.Parse(File.ReadAllBytes(resultPath));
        Assert.True(result.RootElement.GetProperty("acknowledged").GetBoolean());
    }

    [Fact]
    public void InstalledResultOverridesCompatibilityPendingInPersistentNotice()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "last-update-result.json"),
            "{\"schemaVersion\":1,\"id\":\"result-unsafe\",\"kind\":\"Installed\",\"title\":\"Update installed\",\"message\":\"Installed.\",\"occurredUtc\":\"2026-08-11T20:00:00Z\",\"acknowledged\":false}");
        var monitor = new UpdateNotificationMonitor(
            _root,
            () => CompatibilityDecision.ForUnknownBuild(170002));

        Assert.Equal(UpdateNotificationKind.Installed, monitor.Current.Kind);
        Assert.Equal("Installed.", monitor.Current.Message);
        Assert.Equal(UpdateNotificationKind.Installed, monitor.CurrentResult!.Kind);
        Assert.True(monitor.HasUnacknowledgedResult);
    }

    [Fact]
    public async Task AcknowledgingResultADoesNotOverwriteNewerResultB()
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, "last-update-result.json");
        File.WriteAllText(path, ResultJson("result-a", "Installed"));
        var monitor = new UpdateNotificationMonitor(_root, () => CompatibleDecision());
        Assert.Equal("Installed.", monitor.CurrentResult!.Message);

        using (FileStream resultLock = File.Open(
            Path.Combine(_root, "last-update-result.lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None))
        {
            Task acknowledgement = Task.Run(monitor.AcknowledgeCurrentResult);
            Assert.NotSame(acknowledgement, await Task.WhenAny(acknowledgement, Task.Delay(150)));
            File.WriteAllText(path, ResultJson("result-b", "RolledBack"));
            resultLock.Dispose();
            await acknowledgement.WaitAsync(TimeSpan.FromSeconds(5));
        }

        using JsonDocument result = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal("result-b", result.RootElement.GetProperty("id").GetString());
        Assert.False(result.RootElement.GetProperty("acknowledged").GetBoolean());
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
            Compatible("0.2.5", "0.2.5"),
            Compatible("2", "2"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"));
    }

    private static string ResultJson(string id, string kind) =>
        $"{{\"schemaVersion\":1,\"id\":\"{id}\",\"kind\":\"{kind}\",\"title\":\"{kind}\",\"message\":\"{kind}.\",\"occurredUtc\":\"2026-08-11T20:00:00Z\",\"acknowledged\":false}}";

    private sealed class RecordingInstaller : ILiveOfficialArcDpsInstallerLauncher
    {
        public int LaunchCount { get; private set; }
        public OfficialArcDpsConfirmation? Confirmation { get; private set; }
        public void Launch() => LaunchCount++;
        public void Launch(OfficialArcDpsConfirmation confirmation)
        {
            Confirmation = confirmation;
            LaunchCount++;
        }
    }
}

