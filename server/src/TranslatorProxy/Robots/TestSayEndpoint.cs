using System.Net;
using TranslatorProxy.History;
using TranslatorProxy.Pipeline;

namespace TranslatorProxy.Robots;

public sealed record TestSayRequest(string Text, string? Lang, string? Robot);

public static class TestSayEndpoint
{
    public static void Map(WebApplication app) =>
        app.MapPost("/test/say", async (HttpContext ctx, TestSayRequest req, RobotSocketHandler robots, ITextToSpeech tts,
            IServiceProvider sp, ILogger<TestSayRequest> log) =>
        {
            var ip = ctx.Connection.RemoteIpAddress;
            if (ip is not null && !IPAddress.IsLoopback(ip)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return await RobotSay.SayAsync(req.Robot ?? "robot-01", req.Text, req.Lang, robots, tts, sp.GetService<TtsCache>(), log,
                ctx.RequestAborted);
        });
}
