import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:translator/api/api_client.dart';
import 'package:translator/api/languages.dart';
import 'package:translator/push/push_settings.dart';
import 'package:translator/screens/control_screen.dart';

import 'helpers.dart';

Map<String, dynamic> robotJson({int volume = 60, bool online = true, String target = 'en'}) => {
      'id': 'robot-01',
      'online': online,
      'state': 'idle',
      'volume': volume,
      'direction': 'auto',
      'target': target,
      'fw': '1',
      'boot': 'b',
    };

void main() {
  testWidgets('loads settings, changes target, direction and volume, says text', (tester) async {
    final requests = <http.Request>[];
    final targets = <String>[];
    final api = ApiClient(testConnection, client: MockClient((r) async {
      requests.add(r);
      if (r.method == 'GET') return jsonResponse(robotJson(target: 'ja'));
      if (r.method == 'PUT') {
        final b = jsonDecode(r.body) as Map<String, dynamic>;
        return jsonResponse({'volume': b['volume'] ?? 60, 'direction': b['direction'] ?? 'auto', 'target': b['target'] ?? 'ja'});
      }
      return jsonResponse({'ok': true, 'ms': 900});
    }));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api, onTarget: targets.add))));
    await tester.pumpAndSettle();
    expect(find.text('Âm lượng: 60%'), findsOneWidget);
    expect(find.text('Ngôn ngữ của khách'), findsOneWidget);
    final picker = tester.widget<DropdownButton<String>>(find.byKey(const Key('target')));
    expect(picker.value, 'ja');
    expect(picker.items!.map((i) => i.value), guestLanguages);
    expect(targets, ['ja']);

    await tester.tap(find.byKey(const Key('target')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tiếng Hàn').last);
    await tester.pumpAndSettle();
    expect(requests.last.method, 'PUT');
    expect(jsonDecode(requests.last.body), {'target': 'ko'});
    expect(tester.widget<DropdownButton<String>>(find.byKey(const Key('target'))).value, 'ko');
    expect(targets, ['ja', 'ko']);

    expect(find.text('Tự nhận'), findsOneWidget);
    expect(find.text('Việt → khách'), findsOneWidget);
    await tester.tap(find.text('Khách → Việt'));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'direction': 'to-vi'});

    await tester.drag(find.byKey(const Key('volume')), const Offset(-1000, 0));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'volume': 0});
    expect(find.text('Âm lượng: 0%'), findsOneWidget);

    await tester.enterText(find.byKey(const Key('say-text')), 'Xin chào các bạn');
    await tester.ensureVisible(find.byKey(const Key('say-lang')));
    await tester.pumpAndSettle();
    expect(tester.widget<DropdownButton<String>>(find.byKey(const Key('say-lang'))).items!.map((i) => i.value), sayLanguages);
    await tester.tap(find.byKey(const Key('say-lang')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tiếng Hàn').last);
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.byKey(const Key('say')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('say')));
    await tester.pumpAndSettle();
    expect(requests.last.url.path, '/api/robots/robot-01/say');
    expect(jsonDecode(requests.last.body), {'text': 'Xin chào các bạn', 'lang': 'ko'});
    expect(find.text('Đã gửi cho robot'), findsOneWidget);
  });

  testWidgets('say validates the text and shows server errors', (tester) async {
    final requests = <http.Request>[];
    final api = ApiClient(testConnection, client: MockClient((r) async {
      requests.add(r);
      if (r.method == 'GET') return jsonResponse(robotJson(online: false));
      return jsonResponse({'error': 'robot_offline'}, 404);
    }));
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ControlScreen(api: api))));
    await tester.pumpAndSettle();

    await tester.ensureVisible(find.byKey(const Key('say')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('say')));
    await tester.pumpAndSettle();
    expect(find.text('Nhập câu cho robot nói'), findsOneWidget);
    expect(requests.where((r) => r.method == 'POST'), isEmpty);

    await tester.enterText(find.byKey(const Key('say-text')), 'Hello');
    await tester.ensureVisible(find.byKey(const Key('say')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('say')));
    await tester.pumpAndSettle();
    expect(find.text('Robot đang ngoại tuyến'), findsOneWidget);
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
}
