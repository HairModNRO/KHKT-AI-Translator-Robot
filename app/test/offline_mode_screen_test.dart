import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/offline/offline_host.dart';
import 'package:translator/screens/offline_check_screen.dart';
import 'package:translator/screens/offline_mode_screen.dart';
import 'package:translator/screens/wifi_setup_screen.dart';

import 'helpers.dart';

void main() {
  testWidgets('waits for the robot, then shows it connected and the new sentence', (tester) async {
    final engine = FakeOfflineEngine();
    final host = OfflineHost(engine, onUtterance: (_) {}, port: 0, address: InternetAddress.loopbackIPv4);
    await tester.pumpWidget(MaterialApp(home: OfflineModeScreen(engine: engine, host: host)));
    expect(find.text('Đang chờ robot nối iPhone…'), findsOneWidget);
    expect(find.text('Chỉ dịch Việt – Anh'), findsOneWidget);
    expect(find.text('Chưa có câu nào.'), findsOneWidget);

    late WebSocket ws;
    await tester.runAsync(() async {
      await host.start();
      ws = await WebSocket.connect('ws://127.0.0.1:${host.port}/ws/robot?id=robot-01');
      final messages = ws.asBroadcastStream();
      ws.add(jsonEncode({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0}));
      await messages.first;
      ws.add(jsonEncode({'type': 'start'}));
      ws.add(Uint8List(800));
      ws.add(jsonEncode({'type': 'end'}));
      await messages.firstWhere((m) => m is String && m.contains('"tts_end"'));
    });
    await tester.pump();
    expect(find.text('Robot đã nối iPhone'), findsOneWidget);
    expect(find.text('Xin chào'), findsOneWidget);
    expect(find.text('Hello'), findsOneWidget);

    await tester.runAsync(() async {
      await ws.close();
      await Future<void>.delayed(const Duration(milliseconds: 100));
    });
    host.dispose();
  });

  testWidgets('opens hotspot WiFi setup and the pack check', (tester) async {
    final engine = FakeOfflineEngine();
    final host = OfflineHost(engine, onUtterance: (_) {}, port: 0, address: InternetAddress.loopbackIPv4);
    await tester.pumpWidget(MaterialApp(home: OfflineModeScreen(engine: engine, host: host, ble: FakeRobotBle())));

    Future<void> settle() async {
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 500));
    }

    await tester.tap(find.byKey(const Key('offline-wifi')));
    await settle();
    expect(find.byType(WifiSetupScreen), findsOneWidget);
    await tester.pageBack();
    await settle();
    await tester.pump(const Duration(seconds: 16));

    await tester.tap(find.byKey(const Key('offline-check')));
    await settle();
    expect(find.byType(OfflineCheckScreen), findsOneWidget);
    expect(find.byKey(const Key('download-phrasebook')), findsNothing);
    host.dispose();
  });

  testWidgets('without Bluetooth the WiFi step has no button', (tester) async {
    final engine = FakeOfflineEngine();
    final host = OfflineHost(engine, onUtterance: (_) {}, port: 0, address: InternetAddress.loopbackIPv4);
    await tester.pumpWidget(MaterialApp(home: OfflineModeScreen(engine: engine, host: host)));
    expect(tester.widget<ListTile>(find.byKey(const Key('offline-wifi'))).onTap, isNull);
    host.dispose();
  });
}
