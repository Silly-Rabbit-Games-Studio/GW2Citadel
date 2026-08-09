using System.Runtime.InteropServices;

namespace GW2Citadel.Core;

internal static class NativeMethods
{
	[DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
	internal static extern int GetWindowLong(nint window, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true)]
	internal static extern int SetWindowLong(nint window, int index, int value);
}
