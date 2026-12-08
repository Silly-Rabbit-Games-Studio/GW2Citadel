using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using GW2Citadel.Core;
using GW2Citadel.Updates;

namespace GW2Citadel;

public class App : Application
{
	private bool _contentLoaded;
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
			: UpdateApplicationLifetime.CreateDefault();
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

	[DebuggerNonUserCode]
	[GeneratedCode("PresentationBuildTasks", "9.0.18.0")]
	public void InitializeComponent()
	{
		if (!_contentLoaded)
		{
			_contentLoaded = true;
			Uri resourceLocator = new Uri("/GW2Citadel;component/app.xaml", UriKind.Relative);
			Application.LoadComponent(this, resourceLocator);
		}
	}

	[STAThread]
	[DebuggerNonUserCode]
	[GeneratedCode("PresentationBuildTasks", "9.0.18.0")]
	public static void Main()
	{
		App app = new App();
		app.InitializeComponent();
		app.Run();
	}
}
