using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Core;

public sealed class ArcBridgeClient : IDisposable
{
	private const string PipeName = "arcdps-bridge";

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private Task? _worker;

	public event Action<bool, string>? ConnectionChanged;

	public event Action<JsonElement>? EventReceived;

	public void Start()
	{
		if (_worker == null)
		{
			_worker = Task.Run(() => RunAsync(_stop.Token));
		}
	}

	private async Task RunAsync(CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			try
			{
				using NamedPipeClientStream pipe = new NamedPipeClientStream(".", "arcdps-bridge", PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Impersonation);
				await pipe.ConnectAsync(1500, token);
				pipe.ReadMode = PipeTransmissionMode.Message;
				using JsonDocument connectionJson = JsonDocument.Parse(await ReadMessageAsync(pipe, token));
				JsonElement rootElement = connectionJson.RootElement;
				JsonElement value;
				JsonElement value2;
				bool legacyV1 = rootElement.TryGetProperty("type", out value) && string.Equals(value.GetString(), "info", StringComparison.OrdinalIgnoreCase) && rootElement.TryGetProperty("info", out value2);
				if (!legacyV1 && (!rootElement.TryGetProperty("data", out var value3) || !value3.TryGetProperty("success", out var value4) || !value4.GetBoolean()))
				{
					throw new IOException("Bridge rejected the connection.");
				}
				string s = (legacyV1 ? "{\"subscribe\":7}" : JsonSerializer.Serialize(new
				{
					protocol = "JSON",
					subscribe = new string[9] { "ConnectionStatus", "BridgeInfo", "Status", "Closing", "CombatEvent", "SquadStatus", "SquadAdd", "SquadUpdate", "SquadRemove" }
				}));
				byte[] bytes = Encoding.UTF8.GetBytes(s);
				await pipe.WriteAsync(bytes, token);
				await pipe.FlushAsync(token);
				using JsonDocument statusJson = JsonDocument.Parse(await ReadMessageAsync(pipe, token));
				JsonElement rootElement2 = statusJson.RootElement;
				if (!((!legacyV1) ? (rootElement2.TryGetProperty("data", out var value5) && value5.TryGetProperty("success", out var value6) && value6.GetBoolean()) : (rootElement2.TryGetProperty("status", out var value7) && value7.TryGetProperty("success", out var value8) && value8.GetBoolean())))
				{
					throw new IOException("Bridge rejected the event subscription.");
				}
				this.ConnectionChanged?.Invoke(arg1: true, "arcDPS bridge connected");
				while (pipe.IsConnected && !token.IsCancellationRequested)
				{
					string text = await ReadMessageAsync(pipe, token);
					if (string.IsNullOrWhiteSpace(text))
					{
						continue;
					}
					using JsonDocument jsonDocument = JsonDocument.Parse(text);
					Action<JsonElement>? action = this.EventReceived;
					if (action != null)
					{
						value2 = jsonDocument.RootElement;
						action(value2.Clone());
					}
					value2 = jsonDocument.RootElement;
					if (value2.TryGetProperty("type", out var value9) && value9.GetString() == "Closing")
					{
						break;
					}
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				break;
			}
			catch (Exception) when (!token.IsCancellationRequested)
			{
				this.ConnectionChanged?.Invoke(arg1: false, "Waiting for arcdps_bridge.dll");
				try
				{
					await Task.Delay(5000, token);
				}
				catch (OperationCanceledException)
				{
					break;
				}
			}
		}
	}

	private static async Task<string> ReadMessageAsync(NamedPipeClientStream pipe, CancellationToken token)
	{
		using MemoryStream buffer = new MemoryStream();
		byte[] chunk = new byte[8192];
		do
		{
			int num = await pipe.ReadAsync(chunk, token);
			if (num == 0)
			{
				throw new IOException("The arcDPS bridge closed the pipe.");
			}
			buffer.Write(chunk, 0, num);
		}
		while (!pipe.IsMessageComplete);
		return Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\0');
	}

	public void Dispose()
	{
		_stop.Cancel();
		try
		{
			_worker?.Wait(TimeSpan.FromSeconds(2L));
		}
		catch
		{
		}
		_stop.Dispose();
	}
}
