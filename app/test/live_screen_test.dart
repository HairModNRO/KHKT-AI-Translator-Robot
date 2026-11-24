import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/api/models.dart';
import 'package:translator/live/live_events.dart';
import 'package:translator/offline/offline_engine.dart';
import 'package:translator/offline/offline_host.dart';
import 'package:translator/screens/live_screen.dart';

import 'helpers.dart';

void main() {
  testWidgets('shows connection, robot state and new utterances', (tester) async {
    final fake = FakeConnector();
    final live = LiveEvents(testConnection, connector: fake.call);
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: LiveScreen(live: live, viEnOnly: ValueNotifier(false)))));
    expect(find.text('Đang kết nối máy chủ…'), findsOneWidget);
    expect(find.text('Chưa có câu nào, hãy nói với robot.'), findsOneWidget);

    live.start();
    await tester.pump();
    await tester.pump();
    expect(find.text('Robot ngoại tuyến'), findsOneWidget);

    fake.controllers.single.add(jsonEncode({'type': 'state', 'robot': 'robot-01', 'online': true, 'state': 'speaking', 'fw': '1', 'boot': 'b'}));
    fake.controllers.single.add(jsonEncode({'type': 'utterance', ...utteranceJson(src: 'Xin chào', tgt: 'Hello')}));
    await tester.pump();
    await tester.pump();
    expect(find.text('Robot đang nói'), findsOneWidget);
    expect(find.text('Xin chào'), findsOneWidget);
    expect(find.text('Hello'), findsOneWidget);
    expect(find.textContaining('Tiếng Việt → Tiếng Anh'), findsOneWidget);
    expect(find.text('Offline chỉ dịch Việt – Anh'), findsNothing);
    live.dispose();
  });

  testWidgets('offline robot shows the offline banner and local utterances', (tester) async {
    final live = LiveEvents(testConnection, connector: FakeConnector().call);
    final engine = FakeOfflineEngine();
    final viEnOnly = ValueNotifier(true);
    final host = OfflineHost(engine, onUtterance: live.addLocal, port: 0, address: InternetAddress.loopbackIPv4);
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: LiveScreen(live: live, offline: host, viEnOnly: viEnOnly))));
    late WebSocket ws;
    await tester.runAsync(() async {
      await host.start();
      ws = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
      final messages = ws.asBroadcastStream();
      ws.add('{"type":"hello"}');
      await messages.first;
    });
    live.addLocal(Utterance(
        robot: defaultRobotId, at: DateTime(2026), srcLang: 'vi', srcText: 'Cảm ơn', tgtLang: 'en', tgtText: 'Thank you',
        route: 'apple', audioMs: 900));
    await tester.pump();
    expect(find.text('Offline: robot đang dịch bằng iPhone'), findsOneWidget);
    expect(find.text('Offline chỉ dịch Việt – Anh'), findsNothing);
    viEnOnly.value = false;
    await tester.pump();
    expect(find.text('Offline chỉ dịch Việt – Anh'), findsOneWidget);
    expect(find.text('Cảm ơn'), findsOneWidget);
    await tester.runAsync(() async {
      await ws.close();
      await Future<void>.delayed(const Duration(milliseconds: 100));
    });
    host.dispose();
    live.dispose();
  });

  testWidgets('missing pack shows where to install it', (tester) async {
    final live = LiveEvents(testConnection, connector: FakeConnector().call);
    final engine = FakeOfflineEngine()..translateError = const OfflineMissing('translation');
    final host = OfflineHost(engine, onUtterance: live.addLocal, port: 0, address: InternetAddress.loopbackIPv4);
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: LiveScreen(live: live, offline: host))));
    late WebSocket ws;
    await tester.runAsync(() async {
      await host.start();
      ws = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
      final messages = ws.asBroadcastStream();
      ws.add(jsonEncode({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0}));
      await messages.first;
      ws.add(jsonEncode({'type': 'start'}));
      ws.add(jsonEncode({'type': 'end'}));
      await messages.firstWhere((m) => m is String && m.contains('"idle"'));
    });
    await tester.pump();
    expect(find.text('Thiếu gói nghe/dịch – vào Điều khiển › Kiểm tra offline'), findsOneWidget);
    await tester.runAsync(() async {
      await ws.close();
      await Future<void>.delayed(const Duration(milliseconds: 100));
    });
    host.dispose();
    live.dispose();
  });

  testWidgets('offline server bind failure is shown', (tester) async {
    final live = LiveEvents(testConnection, connector: FakeConnector().call);
    late ServerSocket blocker;
    late OfflineHost host;
    await tester.runAsync(() async {
      blocker = await ServerSocket.bind(InternetAddress.loopbackIPv4, 0);
      host = OfflineHost(FakeOfflineEngine(), onUtterance: live.addLocal, port: blocker.port, address: InternetAddress.loopbackIPv4);
      await host.start();
    });
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: LiveScreen(live: live, offline: host))));
    expect(find.textContaining('Không mở được máy chủ offline: '), findsOneWidget);
    host.dispose();
    live.dispose();
    await tester.runAsync(blocker.close);
  });
}
