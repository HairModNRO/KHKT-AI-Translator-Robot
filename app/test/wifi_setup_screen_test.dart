import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/ble/robot_ble.dart';
import 'package:translator/screens/wifi_setup_screen.dart';

import 'helpers.dart';

Future<FakeRobotBle> openForm(WidgetTester tester, {FakeRobotBle? ble}) async {
  final fake = ble ?? FakeRobotBle();
  await tester.pumpWidget(MaterialApp(
    home: WifiSetupScreen(ble: fake, host: '15.235.204.230', port: 14445, scanTimeout: const Duration(seconds: 1)),
  ));
  await tester.pump();
  await tester.pump();
  await tester.tap(find.byKey(const Key('robot-r1')));
  await tester.pumpAndSettle();
  return fake;
}

void main() {
  testWidgets('finds the robot, picks a network and sends the config', (tester) async {
    final fake = await openForm(tester);
    expect(find.text('B'), findsOneWidget);
    expect(tester.widget<TextField>(find.byKey(const Key('ssid'))).controller!.text, 'Cu');
    expect(tester.widget<TextField>(find.byKey(const Key('host'))).controller!.text, '15.235.204.230');
    await tester.tap(find.text('B'));
    await tester.enterText(find.byKey(const Key('pass')), 'matkhau123');
    await tester.ensureVisible(find.byKey(const Key('send')));
    await tester.tap(find.byKey(const Key('send')));
    await tester.pumpAndSettle();
    expect(jsonDecode(fake.link.sent.single),
        {'ssid': 'B', 'pass': 'matkhau123', 'host': '15.235.204.230', 'port': 14445});
    fake.link.emit('testing');
    await tester.pumpAndSettle();
    expect(find.text('Robot đang thử kết nối…'), findsOneWidget);
    fake.link.emit('ok');
    await tester.pumpAndSettle();
    expect(find.text('Xong! Robot đang khởi động lại'), findsOneWidget);
    expect(find.byKey(const Key('finish')), findsOneWidget);
  });

  testWidgets('wrong password keeps the form usable', (tester) async {
    final fake = await openForm(tester);
    await tester.enterText(find.byKey(const Key('pass')), 'saimatkhau');
    await tester.ensureVisible(find.byKey(const Key('send')));
    await tester.tap(find.byKey(const Key('send')));
    await tester.pumpAndSettle();
    fake.link.emit('fail:auth');
    await tester.pumpAndSettle();
    expect(find.text('Sai mật khẩu WiFi'), findsOneWidget);
    expect(tester.widget<FilledButton>(find.byKey(const Key('send'))).onPressed, isNotNull);
  });

  testWidgets('short password is rejected before sending', (tester) async {
    final fake = await openForm(tester);
    await tester.enterText(find.byKey(const Key('pass')), 'abc');
    await tester.ensureVisible(find.byKey(const Key('send')));
    await tester.tap(find.byKey(const Key('send')));
    await tester.pumpAndSettle();
    expect(find.text('Thông tin chưa hợp lệ'), findsOneWidget);
    expect(fake.link.sent, isEmpty);
  });

  testWidgets('pairing refused shows the pairing hint', (tester) async {
    final fake = await openForm(tester, ble: FakeRobotBle(link: FakeRobotLink()..failWrite = true));
    await tester.enterText(find.byKey(const Key('pass')), 'matkhau123');
    await tester.ensureVisible(find.byKey(const Key('send')));
    await tester.tap(find.byKey(const Key('send')));
    await tester.pumpAndSettle();
    expect(find.text('Cần bấm Ghép đôi để gửi mật khẩu'), findsOneWidget);
    expect(fake.link.sent, isEmpty);
  });

  testWidgets('link dropped after sending is treated as possible success', (tester) async {
    final fake = await openForm(tester);
    await tester.enterText(find.byKey(const Key('pass')), 'matkhau123');
    await tester.ensureVisible(find.byKey(const Key('send')));
    await tester.tap(find.byKey(const Key('send')));
    await tester.pumpAndSettle();
    fake.link.drop();
    await tester.pumpAndSettle();
    expect(find.text('Robot đã ngắt Bluetooth — nếu robot vào được WiFi, đèn xanh sẽ sáng'), findsOneWidget);
  });

  testWidgets('rescan reloads the network list', (tester) async {
    final fake = await openForm(tester);
    fake.link.nets = const [WifiNetwork('Moi', -30, false)];
    await tester.tap(find.byKey(const Key('rescan')));
    await tester.pumpAndSettle();
    expect(fake.link.commands, ['scan']);
    fake.link.emit('scanning');
    await tester.pumpAndSettle();
    fake.link.emit('waiting');
    await tester.pumpAndSettle();
    expect(find.text('Moi'), findsOneWidget);
  });

  testWidgets('no robot found shows the button hint', (tester) async {
    await tester.pumpWidget(MaterialApp(
      home: WifiSetupScreen(ble: FakeRobotBle(found: const []), scanTimeout: const Duration(seconds: 1)),
    ));
    await tester.pump();
    await tester.pump(const Duration(seconds: 2));
    await tester.pump();
    expect(find.text('Không tìm thấy robot. Giữ nút nói trong lúc cắm điện khoảng 3 giây rồi thử lại'), findsOneWidget);
  });

  testWidgets('bluetooth off asks to turn it on', (tester) async {
    await tester.pumpWidget(MaterialApp(home: WifiSetupScreen(ble: FakeRobotBle(bleState: BleState.off))));
    await tester.pumpAndSettle();
    expect(find.text('Bật Bluetooth trên iPhone rồi thử lại'), findsOneWidget);
    expect(find.byKey(const Key('retry')), findsOneWidget);
  });

  testWidgets('scan error shows a retry message', (tester) async {
    await tester.pumpWidget(MaterialApp(
      home: WifiSetupScreen(ble: FakeRobotBle(scanError: true), scanTimeout: const Duration(seconds: 1)),
    ));
    await tester.pump();
    await tester.pump();
    expect(find.text('Không quét được Bluetooth, thử lại'), findsOneWidget);
  });

  testWidgets('info failure disconnects the link and returns to search', (tester) async {
    final fake = FakeRobotBle(link: FakeRobotLink()..failInfo = true);
    await tester.pumpWidget(MaterialApp(
      home: WifiSetupScreen(ble: fake, scanTimeout: const Duration(seconds: 1)),
    ));
    await tester.pump();
    await tester.pump();
    await tester.tap(find.byKey(const Key('robot-r1')));
    await tester.pumpAndSettle();
    expect(fake.link.closed, isTrue);
    expect(find.byKey(const Key('search-again')), findsOneWidget);
    expect(find.text('Không kết nối được robot, thử lại'), findsOneWidget);
  });

  testWidgets('double tap on a robot connects once', (tester) async {
    final fake = FakeRobotBle();
    await tester.pumpWidget(MaterialApp(
      home: WifiSetupScreen(ble: fake, scanTimeout: const Duration(seconds: 1)),
    ));
    await tester.pump();
    await tester.pump();
    final tile = find.byKey(const Key('robot-r1'));
    await tester.tap(tile);
    await tester.tap(tile, warnIfMissed: false);
    await tester.pumpAndSettle();
    expect(fake.connects, 1);
  });
}
