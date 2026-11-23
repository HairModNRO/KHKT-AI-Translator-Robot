using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TranslatorProxy.Tests;

sealed class RobotTestClient(WebSocket ws) : IAsyncDisposable
{
    public const string Key = "doi-khoa-nay";
    public long BinaryBytes { get; private set; }

    public static async Task<RobotTestClient> ConnectAsync(WebApplicationFactory<Program> factory, string key = Key)
    {
        var client = factory.Server.CreateWebSocketClient();
        client.ConfigureRequest = r => r.Headers["X-Robot-Key"] = key;
        var ws = await client.ConnectAsync(new Uri("ws://localhost/ws/robot?id=robot-01"), CancellationToken.None);
        return new RobotTestClient(ws);
    }

    public Task SendJsonAsync(string json) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    public Task SendToneAsync(int ms) => SendSilenceAsync(ms, 3277);

    public async Task SendAdpcmToneAsync(int ms)
    {
        var pcm = new short[16 * ms];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(3277 * Math.Sin(2 * Math.PI * 440 * i / 16000.0));
        var bytes = TranslatorProxy.Audio.ImaAdpcm.Encode(pcm);
        for (int off = 0; off < bytes.Length; off += 256)
            await ws.SendAsync(bytes.AsMemory(off, Math.Min(256, bytes.Length - off)),
                WebSocketMessageType.Binary, true, CancellationToken.None);
    }

    public async Task SendSilenceAsync(int ms, short amplitude = 0)
    {
        var bytes = new byte[16 * ms * 2];
        for (int i = 0; i < bytes.Length / 2; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2),
                (short)(amplitude * Math.Sin(2 * Math.PI * 440 * i / 16000.0)));
        for (int off = 0; off < bytes.Length; off += 1024)
            await ws.SendAsync(bytes.AsMemory(off, Math.Min(1024, bytes.Length - off)),
                WebSocketMessageType.Binary, true, CancellationToken.None);
    }

    public async Task<JsonElement> NextJsonAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buf = new byte[8192];
        while (true)
        {
            using var msg = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, cts.Token);
                msg.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);

            if (r.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Server dong socket");
            if (r.MessageType == WebSocketMessageType.Binary) { BinaryBytes += msg.Length; continue; }
            using var doc = JsonDocument.Parse(msg.ToArray());
            return doc.RootElement.Clone();
        }
    }

    public async Task<JsonElement> WaitForAsync(string type, string? state = null)
    {
        while (true)
        {
            var m = await NextJsonAsync();
            if (m.GetProperty("type").GetString() == type &&
                (state is null || m.GetProperty("state").GetString() == state))
                return m;
        }
    }

    public static string Label(JsonElement m)
    {
        var type = m.GetProperty("type").GetString()!;
        return type == "state" ? $"state:{m.GetProperty("state").GetString()}" : type;
    }

    public Task CloseAsync() => ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);

    public ValueTask DisposeAsync()
    {
        ws.Dispose();
        return ValueTask.CompletedTask;
    }
}
