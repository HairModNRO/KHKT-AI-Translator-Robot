using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TranslatorProxy.Tests;

sealed class AppTestClient(WebSocket ws) : IAsyncDisposable
{
    public static async Task<AppTestClient> ConnectAsync(WebApplicationFactory<Program> f, string key = AppTestHost.Key)
    {
        var ws = await f.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri($"ws://localhost/ws/app?key={Uri.EscapeDataString(key)}"), CancellationToken.None);
        return new AppTestClient(ws);
    }

    public WebSocketState State => ws.State;

    public async Task<JsonElement> NextJsonAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buf = new byte[8192];
        using var msg = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buf, cts.Token);
            msg.Write(buf, 0, r.Count);
        } while (!r.EndOfMessage);
        if (r.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Server dong socket");
        using var doc = JsonDocument.Parse(msg.ToArray());
        return doc.RootElement.Clone();
    }

    public async Task<JsonElement> WaitForAsync(Func<JsonElement, bool> match)
    {
        while (true)
        {
            var m = await NextJsonAsync();
            if (match(m)) return m;
        }
    }

    public Task CloseAsync() => ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);

    public ValueTask DisposeAsync()
    {
        ws.Dispose();
        return ValueTask.CompletedTask;
    }
}
