import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/foundation.dart';

import 'ima_adpcm.dart';
import 'offline_engine.dart';
import 'offline_pipeline.dart';

class OfflineSettings {
  const OfflineSettings({this.volume = 75, this.direction = 'auto', this.denoise = false});

  final int volume;
  final String direction;
  final bool denoise;
}

class RobotServer {
  RobotServer(
    this.pipeline, {
    int port = 14445,
    InternetAddress? address,
    this.settings = const OfflineSettings(),
    this.onUtterance,
    this.onState,
    this.onError,
    this.maxUtteranceSeconds = 30,
    this.pipelineTimeout = const Duration(seconds: 45),
  })  : _bindPort = port,
        _address = address ?? InternetAddress.anyIPv4;

  static const sampleRate = 16000;
  static const frameSamples = 512;
  static const adpcmCodec = 'ima-adpcm';
  static const playbackLead = Duration(milliseconds: 800);
  static const bufferMargin = Duration(milliseconds: 500);
  static const maxLead = Duration(seconds: 3);

  final OfflinePipeline pipeline;
  final OfflineSettings settings;
  final void Function(OfflineResult result, int audioMs)? onUtterance;
  final void Function(String state)? onState;
  final void Function(String msg)? onError;
  final int maxUtteranceSeconds;
  final Duration pipelineTimeout;
  final ValueNotifier<bool> connected = ValueNotifier(false);
  final InternetAddress _address;
  final int _bindPort;
  HttpServer? _http;
  _RobotConnection? _current;

  int get port => _http?.port ?? _bindPort;

  Future<void> start() async {
    if (_http != null) return;
    final http = await HttpServer.bind(_address, _bindPort);
    _http = http;
    http.listen(_onRequest, onError: (Object _) {
      if (identical(_http, http)) stop().ignore();
    });
  }

  Future<void> stop() async {
    final http = _http;
    _http = null;
    final current = _current;
    _current = null;
    connected.value = false;
    current?.close().ignore();
    await http?.close(force: true);
  }

  Future<void> _onRequest(HttpRequest request) async {
    if (request.uri.path != '/ws/robot' || !WebSocketTransformer.isUpgradeRequest(request)) {
      request.response.statusCode = HttpStatus.notFound;
      await request.response.close();
      return;
    }
    final WebSocket ws;
    try {
      ws = await WebSocketTransformer.upgrade(request);
    } on Object {
      return;
    }
    if (_http == null) {
      unawaited(ws.close().then<void>((_) {}, onError: (Object _) {}));
      return;
    }
    ws.pingInterval = const Duration(seconds: 10);
    final conn = _RobotConnection(ws, this);
    final old = _current;
    _current = conn;
    connected.value = true;
    old?.close().ignore();
    await conn.run();
    if (_current == conn) {
      _current = null;
      connected.value = false;
    }
  }
}

class _RobotConnection {
  _RobotConnection(this.ws, this.server);

  final WebSocket ws;
  final RobotServer server;
  final BytesBuilder _audio = BytesBuilder(copy: false);
  bool _recording = false;
  bool _adpcm = false;
  bool _micAdpcm = false;
  bool _busy = false;
  bool _closed = false;
  Duration _lead = RobotServer.playbackLead;

  Future<void> run() async {
    try {
      await for (final message in ws) {
        if (message is String) {
          _onText(message);
        } else if (message is List<int>) {
          _onAudio(message);
        }
      }
    } on Object {
      unawaited(ws.close().then<void>((_) {}, onError: (Object _) {}));
    }
    _closed = true;
  }

  Future<void> close() async {
    _closed = true;
    await ws.close();
  }

  bool get _active => identical(server._current, this) && !_closed;

  void _send(Map<String, Object?> m) {
    if (!_closed && ws.closeCode == null) ws.add(jsonEncode(m));
  }

  void _state(String state) {
    _send({'type': 'state', 'state': state});
    if (_active) server.onState?.call(state);
  }

  void _error(String msg) {
    _send({'type': 'error', 'msg': msg});
    if (_active) server.onError?.call(msg);
  }

  void _onText(String json) {
    final Object? decoded;
    try {
      decoded = jsonDecode(json);
    } on FormatException {
      return;
    }
    if (decoded is! Map<String, dynamic>) return;
    switch (decoded['type']) {
      case 'hello':
        _adpcm = decoded['codec'] == RobotServer.adpcmCodec;
        final buf = decoded['buf'] is int ? decoded['buf'] as int : 0;
        final bufferTime = Duration(microseconds: buf * 2 * 1000000 ~/ RobotServer.sampleRate) - RobotServer.bufferMargin;
        _lead = !_adpcm || bufferTime <= RobotServer.playbackLead
            ? RobotServer.playbackLead
            : bufferTime < RobotServer.maxLead
                ? bufferTime
                : RobotServer.maxLead;
        final s = server.settings;
        _send({'type': 'config', 'volume': s.volume, 'dir': s.direction, 'denoise': s.denoise});
      case 'start':
        if (_busy) {
          _send({'type': 'error', 'msg': 'busy'});
          return;
        }
        _audio.clear();
        _micAdpcm = _adpcm;
        _recording = true;
        _state('listening');
      case 'end':
        _finish();
    }
  }

  void _onAudio(List<int> data) {
    if (!_recording) return;
    _audio.add(_micAdpcm ? data : data.sublist(0, data.length & ~1));
    final samples = _micAdpcm ? _audio.length * 2 : _audio.length ~/ 2;
    if (samples >= server.maxUtteranceSeconds * RobotServer.sampleRate) _finish();
  }

  void _finish() {
    if (!_recording) return;
    _recording = false;
    final bytes = _audio.takeBytes();
    final pcm = _micAdpcm ? ImaAdpcm.decode(bytes) : bytesToPcm(bytes);
    _busy = true;
    unawaited(_process(pcm));
  }

  Future<void> _process(Int16List pcm) async {
    final audioMs = pcm.length * 1000 ~/ RobotServer.sampleRate;
    try {
      _state('translating');
      final result = await server.pipeline.run(pcm, server.settings.direction).timeout(server.pipelineTimeout);
      if (result.noSpeech) {
        _send({'type': 'error', 'msg': 'no_speech'});
        return;
      }
      if (!_active) return;
      server.onUtterance?.call(result, audioMs);
      _state('speaking');
      _send({'type': 'tts_start', 'rate': RobotServer.sampleRate, if (_adpcm) 'codec': RobotServer.adpcmCodec});
      final stillPlaying = await _stream(result.tts);
      _send({'type': 'tts_end'});
      if (stillPlaying > Duration.zero) await Future<void>.delayed(stillPlaying);
    } on OfflineMissing {
      _error('offline-missing');
    } on TimeoutException {
      _error('timeout');
    } on Object catch (e) {
      _error('$e');
    } finally {
      _state('idle');
      _busy = false;
    }
  }

  Future<Duration> _stream(Int16List pcm) async {
    final adpcm = _adpcm;
    final lead = _lead;
    final bytes = adpcm ? ImaAdpcm.encode(pcm) : pcmToBytes(pcm);
    final frameBytes = adpcm ? RobotServer.frameSamples ~/ 2 : RobotServer.frameSamples * 2;
    final clock = Stopwatch()..start();
    for (var off = 0, i = 0; off < bytes.length; off += frameBytes, i++) {
      if (_closed || ws.closeCode != null) return Duration.zero;
      final due = Duration(microseconds: (i + 1) * RobotServer.frameSamples * 1000000 ~/ RobotServer.sampleRate) - lead;
      final wait = due - clock.elapsed;
      if (wait > Duration.zero) await Future<void>.delayed(wait);
      if (_closed || ws.closeCode != null) return Duration.zero;
      ws.add(Uint8List.sublistView(bytes, off, off + frameBytes > bytes.length ? bytes.length : off + frameBytes));
    }
    return Duration(microseconds: pcm.length * 1000000 ~/ RobotServer.sampleRate) - clock.elapsed;
  }
}
