using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.Windows;
using GW2Citadel.Core;
using GW2Citadel.Updates;

namespace GW2Citadel;

public class App : Application
{
	private bool _contentLoaded;
	private UpdateApplicationLifetime? _updates;
	private OwnedProviderSession? _combatSession;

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

		_combatSession = new OwnedProviderSession(_updates.CompatibilitySource);
		var updateNotifications = UpdateNotificationMonitor.CreateDefault(
			_updates.CompatibilitySource,
			GameDetector.IsRunning,
			_updates.OfficialArcDpsConfirmation);
		var overlay = new OverlayWindow(_combatSession.Statistics, updateNotifications);
		MainWindow = overlay;
		overlay.Show();
		_combatSession.TryStart();
	}

	protected override void OnExit(ExitEventArgs e)
	{
		try
		{
			_combatSession?.DisposeAsync().AsTask().GetAwaiter().GetResult();
			_updates?.StopAndLaunchInstallerAsync().GetAwaiter().GetResult();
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
