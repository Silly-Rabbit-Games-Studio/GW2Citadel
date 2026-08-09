using System;
using System.Runtime.InteropServices;
using System.Text;

namespace GW2Citadel.Core;

public static class CredentialStore
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct Credential
	{
		public uint Flags;

		public uint Type;

		public string TargetName;

		public string? Comment;

		public long LastWritten;

		public uint CredentialBlobSize;

		public nint CredentialBlob;

		public uint Persist;

		public uint AttributeCount;

		public nint Attributes;

		public string? TargetAlias;

		public string UserName;
	}

	private const string Target = "GW2Citadel/ArenaNetApiKey";

	private const uint Generic = 1u;

	private const uint PersistLocalMachine = 2u;

	public static void Save(string value)
	{
		byte[] bytes = Encoding.Unicode.GetBytes(value);
		nint num = Marshal.AllocCoTaskMem(bytes.Length);
		try
		{
			Marshal.Copy(bytes, 0, num, bytes.Length);
			Credential credential = new Credential
			{
				Type = 1u,
				TargetName = "GW2Citadel/ArenaNetApiKey",
				CredentialBlobSize = (uint)bytes.Length,
				CredentialBlob = num,
				Persist = 2u,
				UserName = Environment.UserName
			};
			if (!CredWrite(ref credential, 0u))
			{
				throw new InvalidOperationException("Windows could not save the API key.");
			}
		}
		finally
		{
			Marshal.FreeCoTaskMem(num);
		}
	}

	public static string? Load()
	{
		if (!CredRead("GW2Citadel/ArenaNetApiKey", 1u, 0u, out var credential))
		{
			return null;
		}
		try
		{
			Credential credential2 = Marshal.PtrToStructure<Credential>(credential);
			return (credential2.CredentialBlob == IntPtr.Zero) ? null : Marshal.PtrToStringUni(credential2.CredentialBlob, (int)credential2.CredentialBlobSize / 2);
		}
		finally
		{
			CredFree(credential);
		}
	}

	public static void Clear()
	{
		CredDelete("GW2Citadel/ArenaNetApiKey", 1u, 0u);
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredWriteW", SetLastError = true)]
	private static extern bool CredWrite(ref Credential credential, uint flags);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredReadW", SetLastError = true)]
	private static extern bool CredRead(string target, uint type, uint flags, out nint credential);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredDeleteW", SetLastError = true)]
	private static extern bool CredDelete(string target, uint type, uint flags);

	[DllImport("advapi32.dll")]
	private static extern void CredFree(nint credential);
}
