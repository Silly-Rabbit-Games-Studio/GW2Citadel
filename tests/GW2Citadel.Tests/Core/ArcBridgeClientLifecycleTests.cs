using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using GW2Citadel.Core;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class ArcBridgeClientLifecycleTests
{
    [Fact]
    public async Task MissingBridgeReportsWaitingAndDisposesWithinBound()
    {
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new ArcBridgeClient();
        client.ConnectionChanged += (connected, status) =>
        {
            if (!connected)
                waiting.TrySetResult(status);
        };

        client.Start();
        Assert.Equal("Waiting for arcdps_bridge.dll", await waiting.Task.WaitAsync(TimeSpan.FromSeconds(3)));

        var stopwatch = Stopwatch.StartNew();
        client.Dispose();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task RejectedOrMismatchedBridgeReportsDisconnectedAndExits()
    {
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new ArcBridgeClient();
        client.ConnectionChanged += (connected, status) =>
        {
            if (!connected)
                waiting.TrySetResult(status);
        };
        var server = RunRejectedServerAsync();

        client.Start();
        Assert.Equal("Waiting for arcdps_bridge.dll", await waiting.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        client.Dispose();
        await server.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task HealthyBridgeConnectsReceivesClosingAndDisposes()
    {
        var connected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new ArcBridgeClient();
        client.ConnectionChanged += (isConnected, status) =>
        {
            if (isConnected)
                connected.TrySetResult(status);
        };
        var server = RunHealthyLegacyServerAsync();

        client.Start();
        Assert.Equal("arcDPS bridge connected", await connected.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await server.WaitAsync(TimeSpan.FromSeconds(3));

        var stopwatch = Stopwatch.StartNew();
        client.Dispose();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
    }

    private static async Task RunRejectedServerAsync()
    {
        using var server = CreateServer();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await WriteMessageAsync(server, "{\"data\":{\"success\":false}}");
    }

    private static async Task RunHealthyLegacyServerAsync()
    {
        using var server = CreateServer();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await WriteMessageAsync(server, "{\"type\":\"info\",\"info\":{}}");
        string subscription = await ReadMessageAsync(server);
        Assert.Equal("{\"subscribe\":7}", subscription);
        await WriteMessageAsync(server, "{\"status\":{\"success\":true}}");
        await Task.Delay(50);
        await WriteMessageAsync(server, "{\"type\":\"Closing\"}");
    }

    private static NamedPipeServerStream CreateServer() =>
        new("arcdps-bridge", PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);

    private static async Task WriteMessageAsync(PipeStream pipe, string message)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(message);
        await pipe.WriteAsync(bytes);
        await pipe.FlushAsync();
    }

    private static async Task<string> ReadMessageAsync(PipeStream pipe)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[1024];
        do
        {
            int read = await pipe.ReadAsync(chunk);
            if (read == 0)
                throw new IOException("Client disconnected before sending its subscription.");
            buffer.Write(chunk, 0, read);
        }
        while (!pipe.IsMessageComplete);
        return Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\0');
    }
}
