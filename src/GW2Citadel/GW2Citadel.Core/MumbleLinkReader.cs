using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace GW2Citadel.Core;

public sealed class MumbleLinkReader : IDisposable
{
	private readonly byte[] _contextBuffer = new byte[256];

	private MemoryMappedFile? _mapping;

	private MemoryMappedViewAccessor? _view;

	public MumbleState TryRead()
	{
		try
		{
			EnsureOpen();
			if (_view == null)
			{
				return default(MumbleState);
			}
			uint num = _view.ReadUInt32(0L);
			uint num2 = _view.ReadUInt32(4L);
			if (num == 0 || num2 == 0)
			{
				return default(MumbleState);
			}
			float x = _view.ReadSingle(8L);
			float y = _view.ReadSingle(12L);
			float z = _view.ReadSingle(16L);
			uint num3 = Math.Min(_view.ReadUInt32(1104L), 256u);
			Array.Clear(_contextBuffer);
			_view.ReadArray(1108L, _contextBuffer, 0, (int)num3);
			int mapId = TryReadMapId(_contextBuffer, (int)num3);
			return new MumbleState(IsConnected: true, num2, mapId, x, y, z);
		}
		catch (FileNotFoundException)
		{
			CloseMapping();
			return default(MumbleState);
		}
		catch (IOException)
		{
			CloseMapping();
			return default(MumbleState);
		}
	}

	private void EnsureOpen()
	{
		if (_mapping == null)
		{
			_mapping = MemoryMappedFile.OpenExisting("MumbleLink", MemoryMappedFileRights.Read);
			_view = _mapping.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.Read);
		}
	}

	private static int TryReadMapId(byte[] context, int contextLength)
	{
		if (contextLength < 32)
		{
			return 0;
		}
		return BitConverter.ToInt32(context, 28);
	}

	private void CloseMapping()
	{
		_view?.Dispose();
		_mapping?.Dispose();
		_view = null;
		_mapping = null;
	}

	public void Dispose()
	{
		CloseMapping();
	}
}
