using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FakeRobot;

string url = "ws://localhost:8000/ws/robot?id=robot-01";
string key = "doi-khoa-nay";
string outPath = "reply.wav";
string? wavPath = null;
for (int i = 0; i < args.Length; i += 2)
{
    string? value = i + 1 < args.Length ? args[i + 1] : null;
    switch (args[i])
    {
        case "--url" when value is not null: url = value; break;
        case "--key" when value is not null: key = value; break;
        case "--wav" when value is not null: wavPath = value; break;
        case "--out" when value is not null: outPath = value; break;
        default:
            Console.Error.WriteLine("Cach dung: FakeRobot [--url ws://...] [--key khoa] [--wav vao.wav] [--out ra.wav]");
            return 2;
    }
}

try
{
    short[] speech = wavPath is null ? Wav.Tone(300, 2.0) : Wav.Read(wavPath);
    using var ws = new ClientWebSocket();
    ws.Options.SetRequestHeader("X-Robot-Key", key);
    await ws.ConnectAsync(new Uri(url), CancellationToken.None);
    Console.WriteLine($"Da noi {url}");

    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
    var reply = new MemoryStream();
    var receiving = ReceiveUntilDoneAsync(ws, reply, timeout.Token);

    await SendTextAsync(ws, """{"type":"hello","fw":"fake-1"}""");
    await SendTextAsync(ws, """{"type":"start"}""");
    byte[] bytes = Wav.ToBytes(speech);
    const int frameBytes = 1024;
    for (int off = 0; off < bytes.Length; off += frameBytes)
    {
        await ws.SendAsync(bytes.AsMemory(off, Math.Min(frameBytes, bytes.Length - off)),
            WebSocketMessageType.Binary, true, CancellationToken.None);
        await Task.Delay(32);
    }
    Console.WriteLine($">> da gui {speech.Length * 1000 / Wav.SampleRate} ms am thanh");
    await SendTextAsync(ws, """{"type":"end"}""");

    bool ok = await receiving;
    Wav.Write(outPath, reply.ToArray());
    Console.WriteLine($"Da luu {outPath}: {reply.Length / 2 * 1000 / Wav.SampleRate} ms am thanh tra ve");
    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "xong", CancellationToken.None);
    return ok ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Loi: {ex.GetType().Name}: {ex.Message}");
    return 1;
}

static Task SendTextAsync(ClientWebSocket ws, string json)
{
    Console.WriteLine($">> {json}");
    return ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
}

static async Task<bool> ReceiveUntilDoneAsync(ClientWebSocket ws, MemoryStream reply, CancellationToken ct)
{
    var buf = new byte[8192];
    bool? result = null;
    while (true)
    {
        using var msg = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buf, ct);
            msg.Write(buf, 0, r.Count);
        } while (!r.EndOfMessage);

        if (r.MessageType == WebSocketMessageType.Close) return false;
        if (r.MessageType == WebSocketMessageType.Binary)
        {
            reply.Write(msg.GetBuffer(), 0, (int)msg.Length);
            continue;
        }
        string json = Encoding.UTF8.GetString(msg.ToArray());
        Console.WriteLine($"<< {json}");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? type = root.GetProperty("type").GetString();
        if (type == "tts_end") result = true;
        if (type == "error") result = false;
        if (type == "state" && root.GetProperty("state").GetString() == "idle" && result is not null)
            return result.Value;
    }
}
