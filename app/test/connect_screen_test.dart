import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/api/api_client.dart';
import 'package:translator/api/connection.dart';
import 'package:translator/api/models.dart';
import 'package:translator/screens/connect_screen.dart';
import 'package:translator/screens/offline_mode_screen.dart';
import 'package:translator/screens/wifi_setup_screen.dart';
import 'package:translator/storage/connection_store.dart';

import 'helpers.dart';

const robot = RobotInfo(id: 'robot-01', online: true, state: 'idle', volume: 100, direction: 'auto');

void main() {
  setUp(() => FlutterSecureStorage.setMockInitialValues({}));

  testWidgets('a successful check saves the connection and reports it', (tester) async {
    final store = ConnectionStore();
    Connection? checked;
    Connection? connected;
    await tester.pumpWidget(MaterialApp(
      home: ConnectScreen(
        store: store,
        onConnected: (c) => connected = c,
        check: (c) async {
          checked = c;
          return robot;
        },
      ),
    ));
    expect(find.text('http://15.235.204.230:14445'), findsOneWidget);
    await tester.enterText(find.byKey(const Key('url')), '10.0.0.5:14445/');
    await tester.enterText(find.byKey(const Key('key')), ' k1 ');
    await tester.tap(find.byKey(const Key('connect')));
    await tester.pumpAndSettle();
    expect(checked?.baseUrl, 'http://10.0.0.5:14445');
    expect(checked?.key, 'k1');
    expect(connected?.baseUrl, 'http://10.0.0.5:14445');
    expect((await store.load())?.key, 'k1');
  });

  testWidgets('a wrong key shows the error and saves nothing', (tester) async {
    final store = ConnectionStore();
    Connection? connected;
    await tester.pumpWidget(MaterialApp(
      home: ConnectScreen(
        store: store,
        onConnected: (c) => connected = c,
        check: (c) async => throw const ApiException(401, 'unauthorized'),
      ),
    ));
    await tester.enterText(find.byKey(const Key('key')), 'sai');
    await tester.tap(find.byKey(const Key('connect')));
    await tester.pumpAndSettle();
    expect(find.text('Sai khoá ứng dụng'), findsOneWidget);
    expect(connected, isNull);
    expect(await store.load(), isNull);
  });

  testWidgets('an empty key asks for one without calling the server', (tester) async {
    var calls = 0;
    await tester.pumpWidget(MaterialApp(
      home: ConnectScreen(
        store: ConnectionStore(),
        onConnected: (_) {},
        check: (c) async {
          calls++;
          return robot;
        },
      ),
    ));
    await tester.tap(find.byKey(const Key('connect')));
    await tester.pumpAndSettle();
    expect(find.text('Nhập khoá ứng dụng'), findsOneWidget);
    expect(calls, 0);
  });

  testWidgets('bluetooth setup button opens the WiFi setup screen', (tester) async {
    await tester.pumpWidget(MaterialApp(
      home: ConnectScreen(store: ConnectionStore(), onConnected: (_) {}, ble: FakeRobotBle(found: const [])),
    ));
    await tester.ensureVisible(find.byKey(const Key('wifi-setup')));
    await tester.tap(find.byKey(const Key('wifi-setup')));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 500));
    expect(find.byType(WifiSetupScreen), findsOneWidget);
    expect(find.text('Cài WiFi cho robot'), findsOneWidget);
    await tester.pumpWidget(const SizedBox());
    await tester.pump(const Duration(seconds: 16));
  });

  testWidgets('no bluetooth button without ble', (tester) async {
    await tester.pumpWidget(MaterialApp(home: ConnectScreen(store: ConnectionStore(), onConnected: (_) {})));
    expect(find.byKey(const Key('wifi-setup')), findsNothing);
    expect(find.byKey(const Key('offline-mode')), findsNothing);
  });

  testWidgets('offline button opens offline mode without a server', (tester) async {
    await tester.pumpWidget(MaterialApp(
      home: ConnectScreen(store: ConnectionStore(), onConnected: (_) {}, offlineEngine: FakeOfflineEngine()),
    ));
    await tester.ensureVisible(find.byKey(const Key('offline-mode')));
    await tester.tap(find.byKey(const Key('offline-mode')));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 500));
    expect(find.byType(OfflineModeScreen), findsOneWidget);
    expect(find.text('Đang chờ robot nối iPhone…'), findsOneWidget);
    await tester.pumpWidget(const SizedBox());
  });
}
