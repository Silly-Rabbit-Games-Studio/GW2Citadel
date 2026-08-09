using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Core;

public sealed class HealingProviderClient : IDisposable
{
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
		string text = default(string);
		while (!token.IsCancellationRequested)
		{
			try
			{
				await using NamedPipeClientStream pipe = new NamedPipeClientStream(".", "gw2citadel-healing", PipeDirection.In, PipeOptions.Asynchronous);
				await pipe.ConnectAsync(1500, token);
				this.ConnectionChanged?.Invoke(arg1: true, "Healing provider connected");
				using StreamReader reader = new StreamReader(pipe);
				while (true)
				{
					bool flag = !token.IsCancellationRequested;
					if (flag)
					{
						text = await reader.ReadLineAsync(token);
						flag = text != null;
					}
					if (flag)
					{
						using (JsonDocument jsonDocument = JsonDocument.Parse(text))
						{
							this.EventReceived?.Invoke(jsonDocument.RootElement.Clone());
						}
						continue;
					}
					break;
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				break;
			}
			catch when (!token.IsCancellationRequested)
			{
				this.ConnectionChanged?.Invoke(arg1: false, "Waiting for GW2Citadel-HealingProvider.dll");
				try
				{
					await Task.Delay(3000, token);
				}
				catch (OperationCanceledException)
				{
					break;
				}
			}
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
		try
		{
			_worker?.Wait(1000);
		}
		catch
		{
		}
		_stop.Dispose();
	}
}
