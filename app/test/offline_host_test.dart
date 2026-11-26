import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/api/models.dart';
import 'package:translator/offline/offline_engine.dart';
import 'package:translator/offline/offline_host.dart';

import 'helpers.dart';

Future<void> utter(WebSocket ws, Stream<dynamic> messages) async {
  ws.add(jsonEncode({'type': 'start'}));
  ws.add(Uint8List(800));
  ws.add(jsonEncode({'type': 'end'}));
  await messages.firstWhere((m) => m is String && m.contains('"idle"'));
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  test('screen stays awake from start to dispose and utterances reach the callback', () async {
    final engine = FakeOfflineEngine();
    final got = <Utterance>[];
    final host = OfflineHost(engine, onUtterance: got.add, port: 0, address: InternetAddress.loopbackIPv4);
    await host.start();
    expect(engine.awake, [true]);
    final ws = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
    final messages = ws.asBroadcastStream();
    ws.add(jsonEncode({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0}));
    await messages.first;
    expect(host.robotConnected, isTrue);

    ws.add(jsonEncode({'type': 'start'}));
    ws.add(Uint8List(800));
    ws.add(jsonEncode({'type': 'end'}));
    await messages.firstWhere((m) => m is String && m.contains('"tts_end"'));
    expect(got.single.srcText, 'Xin chào');
    expect(got.single.tgtText, 'Hello');
    expect(got.single.route, 'apple');
    expect(got.single.robot, defaultRobotId);
    expect(got.single.audioMs, 100);
    expect(host.recent.single.srcText, 'Xin chào');

    await ws.close();
    await Future<void>.delayed(const Duration(milliseconds: 200));
    expect(host.robotConnected, isFalse);
    expect(engine.awake, [true]);
    host.dispose();
    expect(engine.awake, [true, false]);
  });

  test('pause stops the server and resume rebinds it', () async {
    final host = OfflineHost(FakeOfflineEngine(), onUtterance: (_) {}, port: 0, address: InternetAddress.loopbackIPv4);
    await host.start();
    final first = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
    final firstMessages = first.asBroadcastStream();
    first.add(jsonEncode({'type': 'hello'}));
    await firstMessages.first;
    var notified = 0;
    host.addListener(() => notified++);

    host.didChangeAppLifecycleState(AppLifecycleState.paused);
    await firstMessages.drain<void>().timeout(const Duration(seconds: 5));
    await Future<void>.delayed(const Duration(milliseconds: 100));
    expect(host.robotConnected, isFalse);
    expect(notified, greaterThan(0));

    host.didChangeAppLifecycleState(AppLifecycleState.resumed);
    await Future<void>.delayed(const Duration(milliseconds: 200));
    final second = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
    final secondMessages = second.asBroadcastStream();
    second.add(jsonEncode({'type': 'hello'}));
    expect(jsonDecode(await secondMessages.first as String), containsPair('type', 'config'));
    expect(host.robotConnected, isTrue);
    await second.close();
    host.dispose();
  });

  test('missing pack is exposed as lastError until the next good utterance', () async {
    final engine = FakeOfflineEngine()..translateError = const OfflineMissing('translation');
    final host = OfflineHost(engine, onUtterance: (_) {}, port: 0, address: InternetAddress.loopbackIPv4);
    await host.start();
    final ws = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
    final messages = ws.asBroadcastStream();
    ws.add(jsonEncode({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0}));
    await messages.first;
    await utter(ws, messages);
    expect(host.lastError, 'offline-missing');

    engine.translateError = null;
    await utter(ws, messages);
    expect(host.lastError, isNull);
    await ws.close();
    host.dispose();
  });

  test('port in use is reported, not thrown', () async {
    final blocker = await ServerSocket.bind(InternetAddress.loopbackIPv4, 0);
    final host = OfflineHost(FakeOfflineEngine(), onUtterance: (_) {}, port: blocker.port, address: InternetAddress.loopbackIPv4);
    await host.start();
    expect(host.error, isNotNull);
    host.dispose();
    await blocker.close();
  });
}
