using TranslatorProxy.Audio;
using TranslatorProxy.Dashboard;
using TranslatorProxy.History;
using TranslatorProxy.Notify;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Pipeline.Azure;
using TranslatorProxy.Pipeline.Gemini;
using TranslatorProxy.Pipeline.Google;
using TranslatorProxy.Pipeline.Offline;
using TranslatorProxy.Pipeline.OpenRouter;
using TranslatorProxy.Robots;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
});
if (OperatingSystem.IsWindows()) builder.Services.AddWindowsService(o => o.ServiceName = "RobotServer");
bool robotKeyLoaded = false;
builder.Services.Configure<RobotOptions>(builder.Configuration.GetSection("Robot"));
builder.Services.PostConfigure<RobotOptions>(o => robotKeyLoaded = o.ResolveCredentials(builder.Environment.ContentRootPath));
builder.Services.Configure<AudioOptions>(builder.Configuration.GetSection("Audio"));
var history = builder.Configuration.GetSection("History").Get<HistoryOptions>() ?? new HistoryOptions();
builder.Services.AddSingleton(Options.Create(history));
builder.Services.AddSingleton<ConversationContext>();
builder.Services.AddSingleton<IAudioPreprocessor, SpeechPreprocessor>();
builder.Services.AddSingleton<UtteranceDump>();
var azure = builder.Configuration.GetSection("Azure").Get<AzureOptions>() ?? new AzureOptions();
var google = builder.Configuration.GetSection("Google").Get<GoogleOptions>() ?? new GoogleOptions();
var gemini = builder.Configuration.GetSection("Gemini").Get<GeminiOptions>() ?? new GeminiOptions();
var openRouter = builder.Configuration.GetSection("OpenRouter").Get<OpenRouterOptions>() ?? new OpenRouterOptions();
bool online = gemini.Enabled || openRouter.Enabled;
var offline = builder.Configuration.GetSection("Offline").Get<OfflineOptions>() ?? new OfflineOptions();
var appOptions = builder.Configuration.GetSection("App").Get<AppOptions>() ?? new AppOptions();
appOptions.ResolveCredentials(builder.Environment.ContentRootPath);
HistoryDb? historyDb = null;
if (history.Enabled)
{
    var historyLog = LoggerFactory.Create(b => b.AddConsole()).CreateLogger<HistoryDb>();
    try
    {
        historyDb = new HistoryDb(history.Db, historyLog);
        historyLog.LogInformation("Lich su: {Path}", historyDb.Path);
    }
    catch (Exception ex)
    {
        historyLog.LogWarning("Khong mo duoc lich su {Path} ({Message}) -> chay khong luu", history.Db, ex.Message);
    }
}
if (historyDb is not null)
{
    builder.Services.AddSingleton(_ => historyDb);
    builder.Services.AddSingleton(sp => new TtsCache(historyDb, lang => openRouter.Enabled ? (lang == "en" ? openRouter.VoiceEn : openRouter.VoiceVi) : (lang == "en" ? gemini.VoiceEn : gemini.VoiceVi),
        sp.GetRequiredService<ILogger<TtsCache>>()));
}
if (offline.Enabled && (azure.Enabled || google.Enabled))
    throw new InvalidOperationException("Offline:Enabled chi dung chung duoc voi Gemini/OpenRouter, khong dung voi Azure/Google");
if ((azure.Enabled ? 1 : 0) + (google.Enabled ? 1 : 0) + (online ? 1 : 0) > 1)
    throw new InvalidOperationException("Chi bat 1 trong Azure:Enabled / Google:Enabled / (Gemini:Enabled va/hoac OpenRouter:Enabled)");
if (azure.Enabled)
{
    if (!azure.ResolveCredentials(builder.Environment.ContentRootPath))
        throw new InvalidOperationException(
            $"Azure:Enabled=true nhung thieu key/region (dat Azure:Key + Azure:Region hoac tao file {azure.KeyFile} 2 dong: key, region)");
    builder.Services.AddSingleton(Options.Create(azure));
    builder.Services.AddSingleton<AzureSpeechTranslator>();
    builder.Services.AddSingleton<ISpeechToText>(sp => sp.GetRequiredService<AzureSpeechTranslator>());
    builder.Services.AddSingleton<ITranslator>(sp => sp.GetRequiredService<AzureSpeechTranslator>());
    builder.Services.AddSingleton<ITextToSpeech, AzureTextToSpeech>();
}
else if (google.Enabled)
{
    if (!google.ResolveCredentials(builder.Environment.ContentRootPath))
        throw new InvalidOperationException(
            $"Google:Enabled=true nhung thieu API key (dat Google:ApiKey hoac tao file {google.KeyFile} 1 dong: key)");
    builder.Services.AddSingleton(Options.Create(google));
    builder.Services.AddSingleton<ISpeechToText, GoogleSpeechToText>();
    builder.Services.AddSingleton<ITranslator, GoogleTranslator>();
    builder.Services.AddSingleton<ITextToSpeech, GoogleTextToSpeech>();
}
else if (online)
{
    if (gemini.Enabled)
    {
        if (!gemini.ResolveCredentials(builder.Environment.ContentRootPath))
            throw new InvalidOperationException(
                $"Gemini:Enabled=true nhung thieu API key (dat Gemini:ApiKey hoac tao file {gemini.KeyFile} 1 dong: key)");
        builder.Services.AddSingleton(Options.Create(gemini));
        builder.Services.AddHttpClient<GeminiClient>();
        builder.Services.AddSingleton<GeminiSpeechTranslator>();
        builder.Services.AddSingleton<GeminiTextToSpeech>();
    }
    if (openRouter.Enabled)
    {
        if (!openRouter.ResolveCredentials(builder.Environment.ContentRootPath))
            throw new InvalidOperationException(
                $"OpenRouter:Enabled=true nhung thieu API key (dat OpenRouter:ApiKey hoac tao file {openRouter.KeyFile} 1 dong: key)");
        builder.Services.AddSingleton(Options.Create(openRouter));
        builder.Services.AddHttpClient<OpenRouterClient>();
        builder.Services.AddSingleton<OpenRouterSpeechTranslator>();
        builder.Services.AddSingleton<OpenRouterTextToSpeech>();
    }
    builder.Services.AddSingleton(sp => OnlineProviders.Create(sp, gemini.Enabled, openRouter.Enabled));
    if (!offline.Enabled)
    {
        builder.Services.AddSingleton<ISpeechToText>(sp => sp.GetRequiredService<OnlineProviders>().Stt);
        builder.Services.AddSingleton<ITranslator>(sp => sp.GetRequiredService<OnlineProviders>().Mt);
        builder.Services.AddSingleton<ITextToSpeech>(sp => sp.GetRequiredService<OnlineProviders>().Tts);
    }
}
else if (!offline.Enabled)
{
    builder.Services.AddSingleton<ISpeechToText, MockSpeechToText>();
    builder.Services.AddSingleton<ITranslator, MockTranslator>();
    builder.Services.AddSingleton<ITextToSpeech, MockTextToSpeech>();
}
if (offline.Enabled)
{
    builder.Services.AddSingleton(Options.Create(offline));
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<OnlineGate>();
    builder.Services.AddHttpClient<IOfflineSpeech, OfflineClient>(c => c.Timeout = TimeSpan.FromSeconds(offline.TimeoutSeconds));
    builder.Services.AddSingleton<IPhraseBook>(sp =>
    {
        var log = sp.GetRequiredService<ILogger<PhraseBook>>();
        IPhraseBook book;
        if (!File.Exists(offline.PhraseDb))
        {
            log.LogWarning("Khong thay DB cau {Path} -> bo qua buoc tra DB", offline.PhraseDb);
            book = new EmptyPhraseBook();
        }
        else
        {
            try
            {
                var main = new PhraseBook(offline.PhraseDb, offline.MatchThreshold);
                log.LogInformation("DB cau: {Count} cap tu {Path}", main.Count, offline.PhraseDb);
                book = main;
            }
            catch (Exception ex)
            {
                log.LogWarning("DB cau {Path} hong ({Message}) -> bo qua buoc tra DB", offline.PhraseDb, ex.Message);
                book = new EmptyPhraseBook();
            }
        }
        return book;
    });
    builder.Services.AddSingleton(sp =>
    {
        IPhraseBook? learned = null;
        if (historyDb is not null)
        {
            try
            {
                learned = new PhraseBook(historyDb.Path, offline.MatchThreshold);
            }
            catch (Exception ex)
            {
                sp.GetRequiredService<ILogger<PhraseBook>>().LogWarning("Khong doc duoc cau da hoc ({Message})", ex.Message);
            }
        }
        return new HybridSpeechTranslator(
            sp.GetRequiredService<IOfflineSpeech>(),
            sp.GetRequiredService<IPhraseBook>(),
            online ? sp.GetRequiredService<OnlineProviders>().Stt : null,
            online ? sp.GetRequiredService<OnlineProviders>().Mt : null,
            sp.GetRequiredService<OnlineGate>(),
            sp.GetRequiredService<IOptions<OfflineOptions>>(),
            sp.GetRequiredService<ILogger<HybridSpeechTranslator>>(),
            learned);
    });
    builder.Services.AddSingleton<ISpeechToText>(sp => sp.GetRequiredService<HybridSpeechTranslator>());
    builder.Services.AddSingleton<ITranslator>(sp => sp.GetRequiredService<HybridSpeechTranslator>());
    builder.Services.AddSingleton<ITextToSpeech>(sp => new HybridTextToSpeech(
        online ? sp.GetRequiredService<OnlineProviders>().Tts : null,
        sp.GetRequiredService<IOfflineSpeech>(),
        sp.GetRequiredService<OnlineGate>(),
        sp.GetRequiredService<IOptions<OfflineOptions>>(),
        sp.GetRequiredService<ILogger<HybridTextToSpeech>>()));
}
if (online) builder.Services.AddSingleton<ITextInterpreter>(sp => sp.GetRequiredService<OnlineProviders>().Text);
else if (azure.Enabled || google.Enabled || offline.Enabled) builder.Services.AddSingleton<ITextInterpreter, NoTextInterpreter>();
else builder.Services.AddSingleton<ITextInterpreter, MockTextInterpreter>();
builder.Services.AddSingleton<TranslationPipeline>();
builder.Services.AddSingleton<IRobotStore, InMemoryRobotStore>();
var push = builder.Configuration.GetSection("Firebase").Get<PushOptions>() ?? new PushOptions();
if (push.Enabled)
{
    var credentials = push.CredentialsPath(builder.Environment.ContentRootPath);
    if (!File.Exists(credentials))
        throw new InvalidOperationException($"Firebase:Enabled=true nhung thieu file khoa {credentials}");
    builder.Services.AddSingleton<IPushSender>(_ => new FcmPushSender(credentials));
    builder.Services.AddSingleton<INotifier>(sp => new PushNotifier(sp.GetRequiredService<IPushSender>(),
        TimeSpan.FromSeconds(push.OfflineAlertSeconds), TimeProvider.System, sp.GetRequiredService<ILogger<PushNotifier>>()));
}
else
{
    builder.Services.AddSingleton<INotifier, NullNotifier>();
}
builder.Services.AddSingleton<AppEvents>();
builder.Services.AddSingleton<RobotSocketHandler>();
builder.Services.AddSingleton<AppSocketHandler>();

var app = builder.Build();
if (push.Enabled)
{
    try { app.Services.GetRequiredService<INotifier>(); }
    catch (Exception ex) { throw new InvalidOperationException($"File khoa Firebase {push.CredentialsPath(app.Environment.ContentRootPath)} khong hop le: {ex.Message}", ex); }
}
var robotOptions = app.Services.GetRequiredService<IOptions<RobotOptions>>().Value;
RobotOptions.RequireFileKey(Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService(), robotKeyLoaded, robotOptions.KeyFilePath(app.Environment.ContentRootPath));
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(10),
    KeepAliveTimeout = TimeSpan.FromSeconds(30),
});
if (appOptions.Key.Length == 0)
    app.Logger.LogWarning("Chua co khoa app (App:Key hoac file {File}) -> /api va /ws/app tra 503", appOptions.KeyFile);
AppAuth.Use(app, appOptions.Key);
app.MapGet("/health", () => Results.Json(new { ok = true }));
app.Map("/ws/robot", (HttpContext ctx, RobotSocketHandler handler) => handler.HandleAsync(ctx));
app.Map("/ws/app", (HttpContext ctx, AppSocketHandler handler) => handler.HandleAsync(ctx));
TestSayEndpoint.Map(app);
RobotsApi.Map(app);
HistoryApi.Map(app);
OfflineApi.Map(app, offline.PhraseDb);
app.Run();

public partial class Program;
