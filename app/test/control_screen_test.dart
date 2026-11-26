import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:translator/api/api_client.dart';
import 'package:translator/api/languages.dart';
import 'package:translator/api/models.dart';
import 'package:translator/push/push_settings.dart';
import 'package:translator/screens/control_screen.dart';

import 'helpers.dart';

Map<String, dynamic> robotJson({int volume = 60, String direction = 'from-vi', String target = 'ja'}) => {
      'id': 'robot-01',
      'online': true,
      'state': 'idle',
      'volume': volume,
      'direction': direction,
      'target': target,
      'pairA': 'vi',
      'pairB': 'en',
      'fw': '1',
      'boot': 'b',
    };

ApiClient fakeServer(List<http.Request> requests, {Map<String, dynamic>? robot, http.Response Function(http.Request)? onText}) {
  final state = robot ?? robotJson();
  return ApiClient(testConnection, client: MockClient((r) async {
    requests.add(r);
    if (r.method == 'GET') return jsonResponse(state);
    if (r.method == 'PUT') {
      state.addAll(jsonDecode(r.body) as Map<String, dynamic>);
      return jsonResponse({
        for (final k in ['volume', 'direction', 'target', 'pairA', 'pairB']) k: state[k],
      });
    }
    return onText!(r);
  }));
}

void main() {
  testWidgets('three modes: pickers follow the mode and send settings', (tester) async {
    final requests = <http.Request>[];
    final seen = <RobotSettings>[];
    await tester.pumpWidget(MaterialApp(
        home: Scaffold(body: ControlScreen(api: fakeServer(requests), onSettings: seen.add))));
    await tester.pumpAndSettle();

    expect(find.text('Âm lượng: 60%'), findsOneWidget);
    expect(find.text('Việt → Nhật'), findsOneWidget);
    expect(find.text('Ngôn ngữ của khách'), findsOneWidget);
    final target = tester.widget<DropdownButton<String>>(find.byKey(const Key('target')));
    expect(target.value, 'ja');
    expect(target.items!.map((i) => i.value), guestLanguages);
    expect(seen.single.viEnOnly, isFalse);

    await tester.tap(find.byKey(const Key('target')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tiếng Hàn').last);
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'target': 'ko'});
    expect(find.text('Việt → Hàn'), findsOneWidget);

    await tester.tap(find.text('Tự động'));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'direction': 'auto'});
    expect(find.byKey(const Key('target')), findsNothing);
    expect(find.text('Việt → …'), findsOneWidget);
    expect(seen.last.viEnOnly, isTrue);

    await tester.tap(find.text('… ⇄ …'));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'direction': 'pair'});
    expect(find.text('Việt ⇄ Anh'), findsOneWidget);
    expect(find.text('Ngôn ngữ 1'), findsOneWidget);
    expect(find.text('Ngôn ngữ 2'), findsOneWidget);
    final a = tester.widget<DropdownButton<String>>(find.byKey(const Key('pair-a')));
    expect(a.items!.map((i) => i.value), allLanguages.where((c) => c != 'en'));

    await tester.tap(find.byKey(const Key('pair-a')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tiếng Hàn').last);
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'pairA': 'ko'});
    expect(find.text('Hàn ⇄ Anh'), findsOneWidget);
    expect(seen.last.viEnOnly, isFalse);

    await tester.drag(find.byKey(const Key('volume')), const Offset(-1000, 0));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'volume': 0});
    expect(find.text('Âm lượng: 0%'), findsOneWidget);
  });

  testWidgets('longest segment labels fit a 390pt phone', (tester) async {
    tester.view.physicalSize = const Size(390, 844);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    final robot = robotJson(direction: 'pair')
      ..['pairA'] = 'id'
      ..['pairB'] = 'pt';
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: fakeServer([], robot: robot)))));
    await tester.pumpAndSettle();
    expect(find.text('Indonesia ⇄ Bồ Đào Nha'), findsOneWidget);
    final box = tester.getRect(find.byKey(const Key('mode')));
    expect(box.left, greaterThanOrEqualTo(0));
    expect(box.right, lessThanOrEqualTo(390));
    expect(tester.takeException(), isNull);
  });

  testWidgets('deaf box: empty input is refused, text is spoken and shown, errors are shown', (tester) async {
    final requests = <http.Request>[];
    var fail = false;
    final api = fakeServer(requests, onText: (r) => fail
        ? jsonResponse({'error': 'offline'}, 503)
        : jsonResponse({'sourceLang': 'vi', 'text': 'Xin chào', 'targetLang': 'ja', 'translation': 'こんにちは'}));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api))));
    await tester.pumpAndSettle();

    expect(find.text('Phiên dịch cho người khiếm thính'), findsOneWidget);
    await tester.ensureVisible(find.byKey(const Key('speak')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('speak')));
    await tester.pumpAndSettle();
    expect(find.descendant(of: find.byType(SnackBar), matching: find.text('Nhập câu cần nói')), findsOneWidget);
    expect(requests.where((r) => r.method == 'POST'), isEmpty);

    await tester.enterText(find.byKey(const Key('deaf-text')), 'Xin chào');
    await tester.ensureVisible(find.byKey(const Key('speak')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('speak')));
    await tester.pumpAndSettle();
    expect(requests.last.url.path, '/api/robots/robot-01/text');
    expect(jsonDecode(requests.last.body), {'text': 'Xin chào'});
    expect(find.text('Robot đã đọc (Tiếng Nhật): こんにちは'), findsOneWidget);

    fail = true;
    await tester.tap(find.byKey(const Key('speak')));
    await tester.pumpAndSettle();
    expect(find.text('Cần Internet'), findsOneWidget);
  });

  testWidgets('a failed change keeps the previous mode', (tester) async {
    final api = ApiClient(testConnection, client: MockClient((r) async {
      if (r.method == 'GET') return jsonResponse(robotJson());
      return jsonResponse({'error': 'direction_invalid'}, 400);
    }));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api))));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tự động'));
    await tester.pumpAndSettle();
    expect(find.text('Chiều dịch không hợp lệ'), findsOneWidget);
    expect(find.text('Việt → Nhật'), findsOneWidget);
    expect(find.byKey(const Key('target')), findsOneWidget);
  });

  testWidgets('hides the notification switch without push', (tester) async {
    final api = ApiClient(testConnection, client: MockClient((r) async => jsonResponse(robotJson())));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api))));
    await tester.pumpAndSettle();
    expect(find.byKey(const Key('push-per-sentence')), findsNothing);
  });

  testWidgets('switch turns sentence notifications off', (tester) async {
    FlutterSecureStorage.setMockInitialValues({});
    final topics = FakePushTopics();
    final push = PushSettings(topics);
    await push.load();
    final api = ApiClient(testConnection, client: MockClient((r) async => jsonResponse(robotJson())));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api, push: push))));
    await tester.pumpAndSettle();
    final sw = find.byKey(const Key('push-per-sentence'));
    await tester.ensureVisible(sw);
    await tester.tap(sw);
    await tester.pumpAndSettle();
    expect(push.perSentence, isFalse);
    expect(topics.calls.last, '-robot-01-cau');
  });

  testWidgets('wifi setup tile calls back', (tester) async {
    var opened = 0;
    final api = ApiClient(testConnection, client: MockClient((r) async => jsonResponse(robotJson())));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api, onWifiSetup: () => opened++))));
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(find.byKey(const Key('wifi-setup')), 200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.byKey(const Key('wifi-setup')));
    expect(opened, 1);
  });

  testWidgets('offline mode tile calls back', (tester) async {
    var opened = 0;
    final api = ApiClient(testConnection, client: MockClient((r) async => jsonResponse(robotJson())));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api, onOfflineMode: () => opened++))));
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(find.byKey(const Key('offline-mode')), 200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.byKey(const Key('offline-mode')));
    expect(opened, 1);
  });
}
