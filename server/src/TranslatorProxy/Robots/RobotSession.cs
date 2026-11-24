using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using TranslatorProxy.Audio;
using TranslatorProxy.Dashboard;
using TranslatorProxy.History;
using TranslatorProxy.Notify;
using TranslatorProxy.Pipeline;
using TranslatorProxy.Protocol;

namespace TranslatorProxy.Robots;

public sealed class RobotSession(
    string robotId,
    WebSocket ws,
    TranslationPipeline pipeline,
    IRobotStore store,
    INotifier notifier,
    RobotOptions options,
    UtteranceDump dump,
    ConversationContext context,
    HistoryDb? history,
    AppEvents events,
    ILogger<RobotSession> log)
{
    public const int FrameSamples = 512;
    const int MaxMessageBytes = 64 * 1024;
    public const string AdpcmCodec = "ima-adpcm";
    static readonly TimeSpan PlaybackLead = TimeSpan.FromMilliseconds(800);
    static readonly TimeSpan BufferMargin = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan MaxLead = TimeSpan.FromSeconds(3);
    static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);
    static readonly TimeSpan StoreTimeout = TimeSpan.FromSeconds(3);

    readonly SemaphoreSlim _sendLock = new(1, 1);
    readonly MemoryStream _audio = new();
    readonly CancellationTokenSource _abort = new();
    readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    volatile RobotSettings _settings = RobotSettings.Default;
    RobotSettings _utteranceSettings = RobotSettings.Default;
    bool _recording;
    volatile bool _adpcm;
    bool _micAdpcm;
    TimeSpan _lead = PlaybackLead;
    Task _processing = Task.CompletedTask;
    readonly object _gate = new();
    CancellationToken _ct;
    string? _boot;

    public Task Completion => _completion.Task;

    public string? Boot => _boot;

    public bool IsIdle
    {
        get { lock (_gate) return Idle(); }
    }

    bool Idle() => _processing.IsCompleted && !_recording && ws.State == WebSocketState.Open;

    public void Abort()
    {
        _abort.Cancel();
        ws.Abort();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try { await RunCoreAsync(ct); }
        finally { _completion.TrySetResult(); }
    }

    async Task RunCoreAsync(CancellationToken ct)
    {
        if (_abort.IsCancellationRequested) return;
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _abort.Token);
        _ct = sessionCts.Token;
        var stored = await SafeGetAsync(() => store.GetSettingsAsync(robotId));
        _settings = (stored ?? RobotSettings.Default).Clamp(options.MaxVolume);
        await SafeAsync(() => store.SetOnlineAsync(robotId, true, null));
        events.Online(robotId, true);
        await SafeAsync(() => notifier.NotifyOnlineAsync(robotId, true));
        await using var watch = WatchSettingsSafely();
        var heartbeat = HeartbeatAsync(_ct);
        try
        {
            await ReceiveLoopAsync(_ct);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            log.LogInformation("Robot {RobotId} mat ket noi: {Message}", robotId, ex.Message);
        }
        finally
        {
            sessionCts.Cancel();
            _recording = false;
            await heartbeat;
            try { await _processing; }
            catch (Exception ex) { log.LogDebug(ex, "Cau dang xu ly bi huy"); }
            await SafeAsync(() => store.SetOnlineAsync(robotId, false, null));
            events.Online(robotId, false);
            await SafeAsync(() => notifier.NotifyOnlineAsync(robotId, false));
        }
    }

    async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buf = new byte[4096];
        using var msg = new MemoryStream();
        while (ws.State == WebSocketState.Open)
        {
            msg.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    await CloseAsync(WebSocketCloseStatus.NormalClosure, null);
                    return;
                }
                if (msg.Length + r.Count > MaxMessageBytes)
                {
                    await CloseAsync(WebSocketCloseStatus.MessageTooBig, "message too big");
                    return;
                }
                msg.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);

            var data = msg.GetBuffer().AsMemory(0, (int)msg.Length);
            if (r.MessageType == WebSocketMessageType.Text)
                await OnTextAsync(Encoding.UTF8.GetString(data.Span));
            else
                OnAudio(data.Span);
        }
    }

    async Task OnTextAsync(string json)
    {
        var m = ClientMessageParser.Parse(json);
        switch (m?.Type)
        {
            case "hello":
                _boot = m.Boot;
                context.OnHello(robotId, m.Boot);
                events.Online(robotId, true, m.Fw, m.Boot);
                if (m.Fw is not null) await SafeAsync(() => store.SetOnlineAsync(robotId, true, m.Fw));
                _adpcm = m.Codec == AdpcmCodec;
                var bufferTime = TimeSpan.FromSeconds(m.Buf * 2.0 / Pcm.SampleRate) - BufferMargin;
                _lead = !_adpcm || bufferTime <= PlaybackLead ? PlaybackLead : bufferTime < MaxLead ? bufferTime : MaxLead;
                await SendTextAsync(ServerMessages.Config(_settings));
                break;
            case "start":
                bool claimed;
                lock (_gate)
                {
                    claimed = _processing.IsCompleted;
                    if (claimed)
                    {
                        _audio.SetLength(0);
                        _utteranceSettings = _settings;
                        _micAdpcm = _adpcm;
                        _recording = true;
                    }
                }
                if (!claimed)
                {
                    await SendTextAsync(ServerMessages.Error("busy"));
                    break;
                }
                await SetStateAsync(RobotStates.Listening);
                break;
            case "end":
                FinishUtterance();
                break;
            default:
                log.LogWarning("Tin nhan la tu robot {RobotId}: {Json}", robotId, json);
                break;
        }
    }

    void OnAudio(ReadOnlySpan<byte> data)
    {
        if (!_recording) return;
        _audio.Write(_micAdpcm ? data : data[..(data.Length & ~1)]);
        long samples = _micAdpcm ? _audio.Length * 2 : _audio.Length / 2;
        if (samples >= (long)options.MaxUtteranceSeconds * Pcm.SampleRate) FinishUtterance();
    }

    void FinishUtterance()
    {
        if (!_recording) return;
        var bytes = _audio.GetBuffer().AsSpan(0, (int)_audio.Length);
        var pcm = _micAdpcm ? ImaAdpcm.Decode(bytes) : Pcm.FromBytes(bytes);
        lock (_gate)
        {
            _recording = false;
            _processing = ProcessAsync(pcm, _utteranceSettings);
        }
    }

    async Task ProcessAsync(short[] pcm, RobotSettings settings)
    {
        await Task.Yield();
        int audioMs = Pcm.DurationMs(pcm.Length);
        var sinceEnd = Stopwatch.StartNew();
        try
        {
            await SetStateAsync(RobotStates.Translating);
            var result = await pipeline.RunAsync(pcm, settings, context.Recent(robotId), _ct);
            dump.Save(robotId, pcm, settings, result);
            var a = result.Audio;
            log.LogInformation(
                "Utt {RobotId}: {AudioMs} ms, speech {SpeechMs} ms, peak {Peak:F1} dBFS, clip {Clip:F2}% ({Runs} fixed), " +
                "floor {Floor:F1} dBFS, gain {Gain:F1} dB, denoise {Dn}; pre {Pre} / stt {Stt} / mt {Mt} / tts {Tts} ms; {Lang} \"{Text}\"",
                robotId, audioMs, a.SpeechMs, a.PeakDbfs, a.ClippedPct, a.DeclippedRuns, a.NoiseFloorDbfs, a.GainDb, a.Denoised,
                result.Times.PreMs, result.Times.SttMs, result.Times.MtMs, result.Times.TtsMs, result.SourceLang, result.SourceText);
            if (result.NoSpeech)
            {
                await SendTextAsync(ServerMessages.Error("no_speech"));
                return;
            }
            if (!_ct.IsCancellationRequested && result.TranslatedText.Length > 0 && ConversationContext.IsTrusted(result.Route))
                context.Append(robotId, new ContextTurn(result.SourceLang, result.SourceText, result.TargetLang, result.TranslatedText));
            if (!_ct.IsCancellationRequested && history is not null && result.SourceText.Length > 0)
            {
                try
                {
                    history.Add(new HistoryEntry(robotId, _boot, DateTimeOffset.UtcNow, result.SourceLang,
                        result.SourceText, result.TargetLang, result.TranslatedText, result.Route, audioMs));
                }
                catch (Exception ex) { log.LogWarning("Ghi lich su loi: {Message}", ex.Message); }
            }
            if (!_ct.IsCancellationRequested) events.Utterance(robotId, result, audioMs, DateTimeOffset.UtcNow);
            var utterance = new Utterance(result.SourceLang, result.TargetLang, result.SourceText,
                result.TranslatedText, DateTimeOffset.UtcNow, audioMs, "ok", null);
            var persist = Task.WhenAll(
                SafeAsync(() => store.AddUtteranceAsync(robotId, utterance)),
                SafeAsync(() => notifier.NotifyUtteranceAsync(robotId, utterance)));
            await SetStateAsync(RobotStates.Speaking);
            await SendTextAsync(ServerMessages.TtsStart(Pcm.SampleRate, _adpcm ? AdpcmCodec : null));
            log.LogInformation("Utt {RobotId}: first TTS byte {Ms} ms after end", robotId, sinceEnd.ElapsedMilliseconds);
            var stillPlaying = await StreamPcmAsync(result.TtsPcm);
            await SendTextAsync(ServerMessages.TtsEnd());
            await persist;
            if (stillPlaying > TimeSpan.Zero) await Task.Delay(stillPlaying, _ct);
        }
        catch (Exception ex) when (!_ct.IsCancellationRequested)
        {
            log.LogError(ex, "Loi xu ly cau cua robot {RobotId}", robotId);
            var failed = new Utterance("auto", "auto", "", "", DateTimeOffset.UtcNow, audioMs, "error", ex.Message);
            await SafeAsync(() => store.AddUtteranceAsync(robotId, failed));
            await SendTextAsync(ServerMessages.Error(ex.Message));
        }
        finally
        {
            await SetStateAsync(RobotStates.Idle);
        }
    }

    public bool TrySay(short[] pcm)
    {
        lock (_gate)
        {
            if (!Idle()) return false;
            _processing = SayAsync(pcm);
            return true;
        }
    }

    async Task SayAsync(short[] pcm)
    {
        await Task.Yield();
        try
        {
            await SetStateAsync(RobotStates.Speaking);
            await SendTextAsync(ServerMessages.TtsStart(Pcm.SampleRate, _adpcm ? AdpcmCodec : null));
            var stillPlaying = await StreamPcmAsync(pcm);
            await SendTextAsync(ServerMessages.TtsEnd());
            if (stillPlaying > TimeSpan.Zero) await Task.Delay(stillPlaying, _ct);
        }
        catch (Exception ex) when (!_ct.IsCancellationRequested)
        {
            log.LogError(ex, "Loi phat thu cho robot {RobotId}", robotId);
        }
        finally
        {
            await SetStateAsync(RobotStates.Idle);
        }
    }

    async Task<TimeSpan> StreamPcmAsync(short[] pcm)
    {
        bool adpcm = _adpcm;
        var lead = _lead;
        var bytes = adpcm ? ImaAdpcm.Encode(pcm) : Pcm.ToBytes(pcm);
        int frameBytes = adpcm ? FrameSamples / 2 : FrameSamples * 2;
        var clock = Stopwatch.StartNew();
        for (int off = 0, i = 0; off < bytes.Length; off += frameBytes, i++)
        {
            if (ws.State != WebSocketState.Open) return TimeSpan.Zero;
            var due = TimeSpan.FromSeconds((double)(i + 1) * FrameSamples / Pcm.SampleRate) - lead;
            var wait = due - clock.Elapsed;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, _ct);
            await SendAsync(bytes.AsMemory(off, Math.Min(frameBytes, bytes.Length - off)), WebSocketMessageType.Binary);
        }
        return TimeSpan.FromSeconds((double)pcm.Length / Pcm.SampleRate) - clock.Elapsed;
    }

    async Task OnSettingsChangedAsync(RobotSettings settings)
    {
        _settings = settings.Clamp(options.MaxVolume);
        await SendTextAsync(ServerMessages.Config(_settings));
    }

    IAsyncDisposable WatchSettingsSafely()
    {
        try
        {
            return store.WatchSettings(robotId, OnSettingsChangedAsync);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Khong theo doi duoc settings cua robot {RobotId}", robotId);
            return new NoopDisposable();
        }
    }

    async Task HeartbeatAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(HeartbeatInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) await SafeAsync(() => store.TouchAsync(robotId));
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task SetStateAsync(string state)
    {
        await SafeAsync(() => store.SetStateAsync(robotId, state));
        events.State(robotId, state);
        await SendTextAsync(ServerMessages.State(state));
    }

    Task SendTextAsync(string json) => SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text);

    async Task SendAsync(ReadOnlyMemory<byte> data, WebSocketMessageType type)
    {
        await _sendLock.WaitAsync();
        try
        {
            if (ws.State == WebSocketState.Open) await ws.SendAsync(data, type, true, CancellationToken.None);
        }
        catch (WebSocketException ex)
        {
            log.LogDebug(ex, "Gui toi robot {RobotId} that bai", robotId);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    async Task CloseAsync(WebSocketCloseStatus status, string? reason)
    {
        await _sendLock.WaitAsync();
        try
        {
            await ws.CloseOutputAsync(status, reason, CancellationToken.None);
        }
        catch (WebSocketException ex)
        {
            log.LogDebug(ex, "Dong socket robot {RobotId} loi", robotId);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    async Task SafeAsync(Func<Task> action)
    {
        try { await action().WaitAsync(StoreTimeout); }
        catch (TimeoutException) { log.LogWarning("Store/notifier qua 3 s, bo qua (robot {RobotId})", robotId); }
        catch (Exception ex) { log.LogWarning(ex, "Store/notifier loi (robot {RobotId})", robotId); }
    }

    async Task<T?> SafeGetAsync<T>(Func<Task<T>> action) where T : class
    {
        try { return await action().WaitAsync(StoreTimeout); }
        catch (TimeoutException)
        {
            log.LogWarning("Store qua 3 s, bo qua (robot {RobotId})", robotId);
            return null;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Store loi (robot {RobotId})", robotId);
            return null;
        }
    }

    sealed class NoopDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
