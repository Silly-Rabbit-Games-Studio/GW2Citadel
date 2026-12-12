using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using GW2Citadel.Core;
using GW2Citadel.Updates;

namespace GW2Citadel;

public partial class App : Application
{
	private UpdateApplicationLifetime? _updates;
	private OwnedProviderSession? _combatSession;
	private string? _restartExecutable;
	internal StudioUpdateService? StudioUpdates { get; private set; }

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
		bool packageSmoke = Array.Exists(e.Args, argument =>
			string.Equals(argument, "--package-smoke-test", StringComparison.Ordinal));
		_updates = packageSmoke
			? UpdateApplicationLifetime.CreatePackageSmoke()
			: UpdateApplicationLifetime.CreateBuiltInPlugin();
		if (!_updates.Start())
		{
			_updates = null;
			Shutdown();
			return;
		}

		if (!packageSmoke)
			StudioUpdates = new StudioUpdateService();
		_combatSession = new OwnedProviderSession(_updates.CompatibilitySource);
		var updateNotifications = UpdateNotificationMonitor.CreateDefault(
			_updates.CompatibilitySource,
			GameDetector.IsRunning,
			_updates.OfficialArcDpsConfirmation);
		var overlay = new OverlayWindow(_combatSession.Statistics, updateNotifications);
		MainWindow = overlay;
		overlay.Show();
		StudioUpdates?.Start();
		if (!packageSmoke && Array.IndexOf(e.Args, "--complete-app-update") >= 0)
			RefreshStartMenuShortcut();
		_combatSession.TryStart();
		if (!packageSmoke)
			KeepPluginUpdated();
	}

	/// <summary>App updates carry the newest plugin; swap it in once the game is closed.</summary>
	private static void KeepPluginUpdated()
	{
		try
		{
			string? folder = SettingsStore.LoadOrCreate().PluginGameFolder;
			CitadelPlugin.TryAutoUpdate(folder, CitadelPlugin.ReadBundled(), GameDetector.IsRunning, DateTimeOffset.Now);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
		{
			// Best effort: the setup window shows the plugin state and offers a manual update.
		}
	}

	internal void RestartIntoStudioUpdate(string verifiedExecutable)
	{
		if (_restartExecutable != null) return;
		_restartExecutable = verifiedExecutable;
		Shutdown();
	}

	private static void RefreshStartMenuShortcut()
	{
		string? executable = Environment.ProcessPath;
		if (executable == null) return;
		try
		{
			var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
			var shellType = Type.GetTypeFromProgID("WScript.Shell");
			if (programs.Length == 0 || shellType == null) return;
			Directory.CreateDirectory(programs);
			dynamic shell = Activator.CreateInstance(shellType)!;
			try
			{
				dynamic shortcut = shell.CreateShortcut(Path.Combine(programs, "GW2Citadel.lnk"));
				try
				{
					shortcut.TargetPath = executable;
					shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
					shortcut.Arguments = "";
					shortcut.Save();
				}
				finally { Marshal.ReleaseComObject(shortcut); }
			}
			finally { Marshal.ReleaseComObject(shell); }
		}
		catch (Exception error)
		{
			MessageBox.Show($"GW2Citadel has updated. Windows could not save its Start menu shortcut. You can open the updated app here:\n{executable}\n\n{error.Message}", "GW2Citadel");
		}
	}

	protected override void OnExit(ExitEventArgs e)
	{
		try
		{
			StudioUpdates?.Dispose();
			if (_restartExecutable == null)
				KeepPluginUpdated();
			_combatSession?.DisposeAsync().AsTask().GetAwaiter().GetResult();
			_updates?.StopAndLaunchInstallerAsync().GetAwaiter().GetResult();
			if (_restartExecutable != null)
			{
				try
				{
					var start = new ProcessStartInfo(_restartExecutable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(_restartExecutable)! };
					start.ArgumentList.Add("--complete-app-update");
					using var next = Process.Start(start);
				}
				catch (Exception error)
				{
					MessageBox.Show($"Windows could not open the updated GW2Citadel. Open the verified app here:\n{_restartExecutable}\n\n{error.Message}", "GW2Citadel");
				}
			}
		}
		finally
		{
			base.OnExit(e);
		}
	}
}
