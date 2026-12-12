using System;
using System.Diagnostics;
using System.Linq;

namespace GW2Citadel.Core;

public static class GameDetector
{
	private static readonly string[] KnownProcessNames = new string[4] { "Gw2-64", "Gw2", "GuildWars2", "Guild Wars 2" };

	private static readonly string[] KnownWindowTitles = new string[2] { "Guild Wars 2", "Guild Wars 2 Game Client" };

	private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(2L);

	private static readonly object ScanLock = new object();

	private static DateTime _lastScanUtc;

	private static bool _lastResult;

	public static bool IsRunning()
	{
		lock (ScanLock)
		{
			if (DateTime.UtcNow - _lastScanUtc < ScanInterval)
			{
				return _lastResult;
			}
			_lastScanUtc = DateTime.UtcNow;
			_lastResult = ScanNow();
			return _lastResult;
		}
	}

	private static bool ScanNow()
	{
		string[] knownProcessNames = KnownProcessNames;
		Process[] array;
		for (int i = 0; i < knownProcessNames.Length; i++)
		{
			Process[] processesByName = Process.GetProcessesByName(knownProcessNames[i]);
			bool flag = processesByName.Length != 0;
			array = processesByName;
			for (int j = 0; j < array.Length; j++)
			{
				array[j].Dispose();
			}
			if (flag)
			{
				return true;
			}
		}
		array = Process.GetProcesses();
		foreach (Process process in array)
		{
			try
			{
				if (KnownWindowTitles.Any((string title) => process.MainWindowTitle.Contains(title, StringComparison.OrdinalIgnoreCase)))
				{
					return true;
				}
			}
			catch
			{
			}
			finally
			{
				process.Dispose();
			}
		}
		return false;
	}
}
