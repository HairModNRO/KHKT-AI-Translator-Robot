import 'dart:io';

import 'package:flutter/widgets.dart';

import '../api/models.dart';
import 'offline_engine.dart';
import 'offline_pipeline.dart';
import 'robot_server.dart';

class OfflineHost extends ChangeNotifier with WidgetsBindingObserver {
  OfflineHost(this.engine, {required this.onUtterance, int port = 14445, InternetAddress? address}) {
    server = RobotServer(OfflinePipeline(engine), port: port, address: address, onUtterance: _onResult, onError: _onError);
    server.connected.addListener(_onConnected);
  }

  final OfflineEngine engine;
  final void Function(Utterance) onUtterance;
  late final RobotServer server;
  String? error;
  String? lastError;
  final List<Utterance> recent = [];
  bool _disposed = false;
  bool _observing = false;
  Future<void>? _stopping;

  bool get robotConnected => server.connected.value;
  int get port => server.port;

  Future<void> start() async {
    if (_disposed) return;
    if (!_observing) {
      _observing = true;
      WidgetsBinding.instance.addObserver(this);
    }
    engine.keepAwake(true).ignore();
    await _stopping;
    if (_disposed) return;
    try {
      await server.start();
      if (_disposed) {
        server.stop().ignore();
        return;
      }
      error = null;
    } on SocketException catch (e) {
      error = e.message;
    }
    if (!_disposed) notifyListeners();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (_disposed) return;
    if (state == AppLifecycleState.paused) {
      _stopping = server.stop();
      notifyListeners();
    } else if (state == AppLifecycleState.resumed) {
      start().ignore();
    }
  }

  void _onConnected() {
    if (!_disposed) notifyListeners();
  }

  void _onError(String msg) {
    lastError = msg;
    if (!_disposed) notifyListeners();
  }

  void _onResult(OfflineResult r, int audioMs) {
    if (lastError != null) {
      lastError = null;
      if (!_disposed) notifyListeners();
    }
    final u = Utterance(
      robot: defaultRobotId,
      at: DateTime.now(),
      srcLang: r.srcLang,
      srcText: r.srcText,
      tgtLang: r.tgtLang,
      tgtText: r.tgtText,
      route: r.route,
      audioMs: audioMs,
      totalMs: r.sttMs + r.mtMs + r.ttsMs,
    );
    recent.insert(0, u);
    if (recent.length > 20) recent.removeLast();
    if (!_disposed) notifyListeners();
    onUtterance(u);
  }

  @override
  void dispose() {
    _disposed = true;
    if (_observing) WidgetsBinding.instance.removeObserver(this);
    server.connected.removeListener(_onConnected);
    server.stop().ignore();
    engine.keepAwake(false).ignore();
    super.dispose();
  }
}
