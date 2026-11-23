using System.Net.WebSockets;
using System.Text;

namespace TranslatorProxy.Dashboard;

public sealed class AppSocketHandler(AppEvents events, ILogger<AppSocketHandler> log)
{
    public async Task HandleAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var subscription = events.Subscribe();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var receive = ReceiveUntilCloseAsync(ws, cts);
        try
        {
            foreach (var status in events.Statuses()) await SendAsync(ws, AppEvents.StateJson(status), cts.Token);
            await foreach (var json in subscription.Reader.ReadAllAsync(cts.Token)) await SendAsync(ws, json, cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            log.LogDebug("App ngat ket noi: {Message}", ex.Message);
        }
        finally
        {
            cts.Cancel();
            await receive;
        }
        if (ws.State == WebSocketState.CloseReceived)
        {
            try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); }
            catch (WebSocketException ex) { log.LogDebug("Dong socket app loi: {Message}", ex.Message); }
        }
    }

    static async Task ReceiveUntilCloseAsync(WebSocket ws, CancellationTokenSource cts)
    {
        var buf = new byte[1024];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
        }
        finally
        {
            cts.Cancel();
        }
    }

    static Task SendAsync(WebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);
}
