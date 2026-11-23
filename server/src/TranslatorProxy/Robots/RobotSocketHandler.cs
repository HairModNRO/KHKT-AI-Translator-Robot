using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TranslatorProxy.Audio;
using TranslatorProxy.Dashboard;
using TranslatorProxy.History;
using TranslatorProxy.Notify;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.Robots;

public sealed class RobotSocketHandler(
    TranslationPipeline pipeline,
    IRobotStore store,
    INotifier notifier,
    IOptions<RobotOptions> options,
    UtteranceDump dump,
    ConversationContext context,
    ILogger<RobotSession> sessionLog,
    AppEvents events,
    HistoryDb? history = null)
{
    readonly ConcurrentDictionary<string, RobotSession> _active = new();

    public RobotSession? Find(string robotId) => _active.TryGetValue(robotId, out var s) ? s : null;

    public async Task HandleAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        string robotId = ctx.Request.Query["id"].ToString();
        string key = ctx.Request.Headers["X-Robot-Key"].ToString();
        if (!IsAuthorized(robotId, key))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var session = new RobotSession(robotId, ws, pipeline, store, notifier, options.Value, dump, context, history, events, sessionLog);
        RobotSession? old = null;
        _active.AddOrUpdate(robotId, session, (_, prev) => { old = prev; return session; });
        if (old is not null)
        {
            sessionLog.LogInformation("Robot {RobotId} noi lai, dong phien cu", robotId);
            old.Abort();
            try { await old.Completion.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException) { sessionLog.LogWarning("Phien cu cua robot {RobotId} chua dong sau 10 s", robotId); }
        }
        try
        {
            await session.RunAsync(ctx.RequestAborted);
        }
        finally
        {
            _active.TryRemove(KeyValuePair.Create(robotId, session));
        }
    }

    bool IsAuthorized(string robotId, string key) =>
        robotId.Length > 0 && key.Length > 0 &&
        options.Value.Keys.TryGetValue(robotId, out var expected) &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(key));
}
