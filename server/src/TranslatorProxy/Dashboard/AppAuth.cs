using System.Security.Cryptography;
using System.Text;

namespace TranslatorProxy.Dashboard;

public static class AppAuth
{
    public static void Use(WebApplication app, string key) =>
        app.Use(async (ctx, next) =>
        {
            bool socket = ctx.Request.Path.StartsWithSegments("/ws/app");
            if (!socket && !ctx.Request.Path.StartsWithSegments("/api"))
            {
                await next(ctx);
                return;
            }
            if (key.Length == 0)
            {
                await RejectAsync(ctx, StatusCodes.Status503ServiceUnavailable, "app_key_missing");
                return;
            }
            string given = socket ? ctx.Request.Query["key"].ToString() : ctx.Request.Headers["X-App-Key"].ToString();
            if (!Matches(key, given))
            {
                await RejectAsync(ctx, StatusCodes.Status401Unauthorized, "unauthorized");
                return;
            }
            await next(ctx);
        });

    public static bool Matches(string expected, string given) =>
        given.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));

    static Task RejectAsync(HttpContext ctx, int status, string error)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { error });
    }
}
