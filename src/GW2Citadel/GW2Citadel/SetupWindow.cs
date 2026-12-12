using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Core;
using GW2Citadel.Updates;

namespace GW2Citadel;

public sealed class SetupWindow : Window
{
	private sealed record Addon(string Name, string FileName, string OfficialUrl, bool Optional = false);

	private static readonly Addon[] LegacyCombatAddons =
	{
		new Addon("Official arcDPS", "d3d11.dll", CitadelPlugin.ArcDpsOfficialPage)
	};

	private static readonly Addon[] OptionalAddons =
	{
		new Addon("GW2-SCT scrolling combat text", "addons\\gw2-sct.dll", "https://github.com/jake-greygoose/GW2-SCT/releases", Optional: true)
	};

	private readonly TextBox _gameFolder = new TextBox
	{
		Margin = new Thickness(0.0, 5.0, 0.0, 8.0)
	};

	private readonly TextBlock _status = new TextBlock
	{
		Foreground = Brushes.White,
		TextWrapping = TextWrapping.Wrap
	};

	private readonly Button _simplifyButton = new Button
	{
		Content = "SIMPLIFY INSTALLATION",
		Padding = new Thickness(11.0, 6.0, 11.0, 6.0),
		Margin = new Thickness(0.0, 0.0, 0.0, 10.0),
		IsEnabled = false
	};

	private readonly UpdateNotificationMonitor? _updateNotifications;

	private readonly Button _pluginButton = new Button
	{
		Content = "INSTALL / UPDATE CITADEL PLUGIN",
		Padding = new Thickness(11.0, 6.0, 11.0, 6.0),
		Margin = new Thickness(0.0, 0.0, 0.0, 10.0),
		IsEnabled = false
	};

	private readonly Button _arcDpsUpdateButton = new Button
	{
		Content = UpdateNotification.OfficialArcDpsActionLabel,
		HorizontalAlignment = HorizontalAlignment.Left,
		Padding = new Thickness(11.0, 6.0, 11.0, 6.0),
		Margin = new Thickness(0.0, 0.0, 0.0, 10.0),
		Visibility = Visibility.Collapsed
	};

	public SetupWindow(UpdateNotificationMonitor? updateNotifications = null)
	{
		_updateNotifications = updateNotifications;
		base.Title = $"GW2Citadel {typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}";
		base.Width = 650.0;
		base.Height = 680.0;
		base.Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
		_gameFolder.Text = DetectGameFolder();
		Button button = new Button
		{
			Content = "CHECK INSTALLED FILES",
			Padding = new Thickness(11.0, 6.0, 11.0, 6.0),
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0)
		};
		button.Click += delegate
		{
			CheckFiles();
		};
		_simplifyButton.Click += delegate
		{
			SimplifyInstallation();
		};
		_pluginButton.Click += delegate
		{
			InstallPlugin();
		};
		_arcDpsUpdateButton.Click += delegate
		{
			ConfirmOfficialArcDpsUpdate();
		};
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(18.0)
		};
		stackPanel.Children.Add(new TextBlock
		{
			Text = "Add-ons",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			FontSize = 18.0
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = "The Combat Meter (MORE > COMBAT METER) works with nothing installed. The damage, healing, boon, NPC and siege tabs come from the Citadel plugin, which is built into this app. It runs inside official arcDPS. Close Guild Wars 2 and press Install: Citadel fetches arcDPS from its official site if needed, adds the plugin, and keeps both updated after game patches.",
			Foreground = new SolidColorBrush(Color.FromRgb(190, 200, 212)),
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 8.0, 0.0, 10.0)
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = "Guild Wars 2 folder",
			Foreground = Brushes.White
		});
		stackPanel.Children.Add(_gameFolder);
		stackPanel.Children.Add(button);
		stackPanel.Children.Add(_pluginButton);
		stackPanel.Children.Add(_status);
		stackPanel.Children.Add(new TextBlock
		{
			Text = "OFFICIAL ARCDPS",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			Margin = new Thickness(0.0, 14.0, 0.0, 6.0)
		});
		foreach (Addon addon in LegacyCombatAddons)
		{
			Button button2 = new Button
			{
				Content = "OPEN " + addon.Name.ToUpperInvariant(),
				HorizontalAlignment = HorizontalAlignment.Left,
				Padding = new Thickness(9.0, 5.0, 9.0, 5.0),
				Margin = new Thickness(0.0, 2.0, 0.0, 2.0),
				ToolTip = addon.OfficialUrl
			};
			button2.Click += delegate
			{
				OpenOfficialPage(addon);
			};
			stackPanel.Children.Add(button2);
		}
		stackPanel.Children.Add(new TextBlock
		{
			Text = "OPTIONAL INTEGRATIONS",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			Margin = new Thickness(0.0, 14.0, 0.0, 6.0)
		});
		foreach (Addon addon in OptionalAddons)
		{
			Button optionalButton = new Button
			{
				Content = "OPEN " + addon.Name.ToUpperInvariant(),
				HorizontalAlignment = HorizontalAlignment.Left,
				Padding = new Thickness(9.0, 5.0, 9.0, 5.0),
				Margin = new Thickness(0.0, 2.0, 0.0, 2.0),
				ToolTip = addon.OfficialUrl
			};
			optionalButton.Click += delegate { OpenOfficialPage(addon); };
			stackPanel.Children.Add(optionalButton);
		}
		base.Content = new ScrollViewer
		{
			Content = stackPanel,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		base.Loaded += delegate
		{
			CheckFiles();
			RefreshOfficialArcDpsAction();
		};
	}

	private void RefreshOfficialArcDpsAction()
	{
		UpdateNotification? notice = _updateNotifications?.CurrentPlanAction ?? _updateNotifications?.Current;
		_arcDpsUpdateButton.Visibility = notice?.RequiresConfirmation == true
			? Visibility.Visible
			: Visibility.Collapsed;
	}

	private void ConfirmOfficialArcDpsUpdate()
	{
		try
		{
			if (_updateNotifications is null)
				return;
			_updateNotifications.OfficialArcDpsConfirmation.Authorize();
			_status.Text = "Verified official arcDPS update authorized. Waiting for Guild Wars 2 and GW2Citadel to close.";
			_arcDpsUpdateButton.Visibility = Visibility.Collapsed;
			Application.Current.Shutdown();
		}
		catch (Exception ex)
		{
			_status.Text = "Could not authorize the verified arcDPS update: " + ex.Message;
		}
	}

	private void CheckFiles()
	{
		string folder = _gameFolder.Text.Trim().Trim('"');
		byte[]? bundled = CitadelPlugin.ReadBundled();
		CitadelPluginStatus status = CitadelPlugin.Check(folder, bundled ?? Array.Empty<byte>());
		if (status.Plugin == CitadelPluginState.GameNotFound)
		{
			_pluginButton.IsEnabled = false;
			_status.Text = "Guild Wars 2 was not found in that folder.";
			return;
		}
		var list = new List<string>
		{
			(status.ArcDpsFound ? "Found" : "Not found") + " - official arcDPS (d3d11.dll)",
			status.Plugin switch
			{
				CitadelPluginState.UpToDate => "Up to date - Citadel plugin",
				CitadelPluginState.DifferentVersion => "Update available - Citadel plugin (press Install to update)",
				_ => "Not installed - Citadel plugin (press Install)"
			}
		};
		list.AddRange(OptionalAddons.Select((Addon addon) => (File.Exists(Path.Combine(folder, addon.FileName)) ? "Installed" : "Not installed") + " - " + addon.Name + " (optional)"));
		string[] legacy = AddonMigrationPlan.SupersededProviders
			.Concat(new[] { "arcdps_healing_stats.dll" })
			.Where(fileName => File.Exists(Path.Combine(folder, fileName)))
			.ToArray();
		if (legacy.Length > 0)
		{
			list.Add("");
			list.Add("These add-ons are no longer needed for Citadel's tabs (the plugin covers them). You can remove them yourself if you don't use them for anything else:");
			list.AddRange(legacy.Select(fileName => "  " + fileName));
		}
		if (!status.ArcDpsFound)
		{
			list.Add("");
			list.Add("Install will also download official arcDPS from " + CitadelPlugin.ArcDpsOfficialPage + ".");
		}
		list.Add("");
		list.Add(GameDetector.IsRunning() ? "Guild Wars 2 is running. Close it before installing the plugin." : "File check complete. Nothing was changed.");
		_pluginButton.IsEnabled = bundled is not null && status.Plugin != CitadelPluginState.UpToDate;
		_status.Text = string.Join(Environment.NewLine, list);
	}

	private async void InstallPlugin()
	{
		string folder = _gameFolder.Text.Trim().Trim('"');
		_pluginButton.IsEnabled = false;
		string arcNote = "";
		try
		{
			bool gameRunning = GameDetector.IsRunning();
			if (!gameRunning && CitadelPlugin.IsGameFolder(folder) && !File.Exists(Path.Combine(folder, CitadelPlugin.ArcDpsFileName)))
			{
				_status.Text = "Downloading official arcDPS from deltaconnected...";
				ArcDpsPatcher patcher = ArcDpsPatcher.CreateDefault();
				if (await patcher.StageIfNewerAsync(folder, installIfMissing: true, default))
				{
					patcher.ApplyStaged(folder, GameDetector.IsRunning, DateTimeOffset.Now);
					arcNote = " Official arcDPS was downloaded from its own site and installed.";
				}
			}
			byte[] bundled = CitadelPlugin.ReadBundled()
				?? throw new InvalidDataException("This copy of the app has no built-in plugin.");
			string? backup = CitadelPlugin.Install(folder, bundled, GameDetector.IsRunning, DateTimeOffset.Now);
			SettingsStore.Save(SettingsStore.LoadOrCreate() with { PluginGameFolder = folder });
			CheckFiles();
			_status.Text = "Citadel plugin installed." + arcNote +
				(backup is null ? "" : " The previous copy was saved as " + Path.GetFileName(backup) + ".") +
				(gameRunning ? " Guild Wars 2 is running, so it starts using the new plugin the next time you launch the game." : "") +
				(gameRunning && !File.Exists(Path.Combine(folder, CitadelPlugin.ArcDpsFileName))
					? " arcDPS isn't installed yet; close the game and press Install again to add it." : "") +
				" From now on Citadel keeps the plugin updated by itself, even while you play, and updates arcDPS whenever the game is closed." +
				Environment.NewLine + Environment.NewLine + _status.Text;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
			or InvalidDataException or System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException)
		{
			_status.Text = "The plugin was not installed: " + ex.Message;
			_pluginButton.IsEnabled = true;
		}
	}

	private void SimplifyInstallation()
	{
		string folder = _gameFolder.Text.Trim().Trim('"');
		if (!File.Exists(Path.Combine(folder, "Gw2-64.exe")))
		{
			_status.Text = "Guild Wars 2 was not found in that folder.";
			return;
		}
		AddonMigrationPlan plan = AddonMigrationPlan.Create(folder);
		string[] files = plan.Operations
			.Where(operation => operation.Kind == MigrationOperationKind.Backup)
			.Select(operation => Path.GetFileName(operation.Source))
			.ToArray();
		if (files.Length == 0)
		{
			CheckFiles();
			return;
		}

		string preview = plan.BuildConsentSummary();
		if (MessageBox.Show(this, preview, "Simplify installation preview", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
			return;

		string script = Path.Combine(AppContext.BaseDirectory, "GW2Citadel-Self-Repair.ps1");
		string publicKey = Path.Combine(AppContext.BaseDirectory, "trust", "patcher2-signing-public.cer");
		if (!File.Exists(script) || !File.Exists(publicKey))
		{
			_status.Text = "The signed migration helper or pinned public key is missing.";
			return;
		}
		try
		{
			string consentPath = plan.WriteConsent();
			string consentSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(consentPath)));
			var start = new ProcessStartInfo
			{
				FileName = "powershell.exe",
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				WorkingDirectory = AppContext.BaseDirectory
			};
			GW2Citadel.Updates.PowerShellUpdateCheckRunner.UseWindowsPowerShellModules(start);
			foreach (string argument in new[]
			{
				"-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
				"-SimplifyInstallation", "-GamePath", folder, "-InstallRoot", AppContext.BaseDirectory,
				"-PublicKeyPath", publicKey, "-MigrationConsentPath", consentPath,
				"-MigrationConsentSha256", consentSha256,
				"-WaitForProcessId", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
			})
				start.ArgumentList.Add(argument);
			Process.Start(start);
			Application.Current.Shutdown();
		}
		catch (Exception ex)
		{
			_status.Text = "Could not start the migration: " + ex.Message;
		}
	}

	private void OpenOfficialPage(Addon addon)
	{
		try
		{
			Process.Start(new ProcessStartInfo(addon.OfficialUrl)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			_status.Text = "Could not open " + addon.Name + ": " + ex.Message;
		}
	}

	private static string DetectGameFolder()
	{
		var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (Process game in Process.GetProcessesByName("Gw2-64"))
		{
			using (game)
			{
				try
				{
					string? folder = Path.GetDirectoryName(game.MainModule?.FileName);
					if (folder != null && File.Exists(Path.Combine(folder, "Gw2-64.exe"))) folders.Add(folder);
				}
				catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { }
			}
		}
		if (folders.Count > 0) return folders.Count == 1 ? folders.First() : string.Empty;
		return new string[3] { "G:\\Guild wars 2", "C:\\Program Files\\Guild Wars 2", "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Guild Wars 2" }.FirstOrDefault((string path) => File.Exists(Path.Combine(path, "Gw2-64.exe"))) ?? string.Empty;
	}
}
