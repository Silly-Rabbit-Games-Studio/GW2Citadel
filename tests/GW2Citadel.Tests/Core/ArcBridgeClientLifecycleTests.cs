using System.Collections.Concurrent;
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

    [Theory]
    [InlineData(true, "closing")]
    [InlineData(false, "Closing")]
    public async Task ProtocolClosingIsCaseInsensitiveTerminalAndDisconnectsOnce(
        bool legacyV1,
        string closingType)
    {
        string pipeName = $"arcdps-bridge-{Guid.NewGuid():N}";
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transitions = new ConcurrentQueue<bool>();
        using var client = new ArcBridgeClient(pipeName);
        client.ConnectionChanged += (isConnected, _) =>
        {
            transitions.Enqueue(isConnected);
            if (isConnected)
            {
                connected.TrySetResult();
            }
            else if (connected.Task.IsCompleted)
            {
                disconnected.TrySetResult();
            }
        };
        Task server = RunProtocolServerAsync(pipeName, legacyV1, closingType);

        client.Start();
        await connected.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await server.WaitAsync(TimeSpan.FromSeconds(3));
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await client.Completion.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(new[] { true, false }, transitions.ToArray());
    }

    [Fact]
    public async Task ReconnectSubscribesOncePerConnectionAndDoesNotReplayEvents()
    {
        string pipeName = $"arcdps-bridge-{Guid.NewGuid():N}";
        var observed = new ConcurrentQueue<string>();
        using var client = new ArcBridgeClient(pipeName);
        client.EventReceived += json =>
        {
            if (json.TryGetProperty("sequence", out var sequence))
                observed.Enqueue(sequence.GetString()!);
        };

        Task<int> server = RunTwoConnectionServerAsync(pipeName);
        client.Start();

        int subscriptionCount = await server.WaitAsync(TimeSpan.FromSeconds(12));
        await WaitUntilAsync(() => observed.Count == 2, TimeSpan.FromSeconds(2));

        Assert.Equal(2, subscriptionCount);
        Assert.Equal(new[] { "first", "second" }, observed.ToArray());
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

    private static async Task RunProtocolServerAsync(
        string pipeName,
        bool legacyV1,
        string closingType)
    {
        using var server = CreateServer(pipeName);
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await WriteMessageAsync(
            server,
            legacyV1 ? "{\"type\":\"info\",\"info\":{}}" : "{\"data\":{\"success\":true}}");
        string subscription = await ReadMessageAsync(server);
        if (legacyV1)
        {
            Assert.Equal("{\"subscribe\":7}", subscription);
        }
        else
        {
            Assert.Contains("\"Closing\"", subscription, StringComparison.Ordinal);
        }

        await WriteMessageAsync(
            server,
            legacyV1 ? "{\"status\":{\"success\":true}}" : "{\"data\":{\"success\":true}}");
        await WriteMessageAsync(server, $"{{\"type\":\"{closingType}\"}}");
    }

    private static async Task<int> RunTwoConnectionServerAsync(string pipeName)
    {
        int subscriptions = 0;
        foreach (string sequence in new[] { "first", "second" })
        {
            using var server = CreateServer(pipeName);
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(7));
            await WriteMessageAsync(server, "{\"type\":\"info\",\"info\":{}}");
            Assert.Equal("{\"subscribe\":7}", await ReadMessageAsync(server));
            subscriptions++;
            await WriteMessageAsync(server, "{\"status\":{\"success\":true}}");
            await WriteMessageAsync(server, $"{{\"type\":\"CombatEvent\",\"sequence\":\"{sequence}\"}}");
            await Task.Delay(50);
        }

        return subscriptions;
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (!predicate())
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new TimeoutException("Expected bridge events were not observed in time.");
            await Task.Delay(20);
        }
    }

    private static NamedPipeServerStream CreateServer(string pipeName = "arcdps-bridge") =>
        new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);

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
