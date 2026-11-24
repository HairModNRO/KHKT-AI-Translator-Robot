import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:translator/api/api_client.dart';
import 'package:translator/screens/history_screen.dart';

import 'helpers.dart';

void main() {
  testWidgets('pages, plays and searches the history', (tester) async {
    final requests = <Uri>[];
    final api = ApiClient(testConnection, client: MockClient((r) async {
      requests.add(r.url);
      final q = r.url.queryParameters;
      if (q['q'] == 'hai') {
        return jsonResponse({
          'items': [utteranceJson(id: 2, src: 'Hai', tgt: 'Two')],
          'next': null,
        });
      }
      if (q['before'] == '2') {
        return jsonResponse({
          'items': [utteranceJson(id: 1, src: 'Một', tgt: 'One')],
          'next': null,
        });
      }
      return jsonResponse({
        'items': [utteranceJson(id: 3, src: 'Ba', tgt: 'Three'), utteranceJson(id: 2, src: 'Hai', tgt: 'Two')],
        'next': 2,
      });
    }));
    final played = <int>[];
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(body: HistoryScreen(api: api, play: (id) async => played.add(id))),
    ));
    await tester.pumpAndSettle();
    expect(find.text('Ba'), findsOneWidget);
    expect(find.text('Hai'), findsOneWidget);
    expect(requests.first.queryParameters['robot'], 'robot-01');

    await tester.tap(find.byKey(const Key('more')));
    await tester.pumpAndSettle();
    expect(find.text('Một'), findsOneWidget);
    expect(requests[1].queryParameters['before'], '2');
    expect(find.text('Hết lịch sử'), findsOneWidget);

    await tester.tap(find.text('Ba'));
    await tester.pump();
    expect(played, [3]);

    await tester.enterText(find.byKey(const Key('search')), 'hai');
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
    expect(requests.last.queryParameters['q'], 'hai');
    expect(find.text('Ba'), findsNothing);
    expect(find.text('Hai'), findsOneWidget);
  });

  testWidgets('shows the server error and a playback error', (tester) async {
    var disabled = true;
    final api = ApiClient(testConnection, client: MockClient((r) async => disabled
        ? jsonResponse({'error': 'history_disabled'}, 503)
        : jsonResponse({
            'items': [utteranceJson(id: 4, src: 'Bốn', tgt: 'Four')],
            'next': null,
          })));
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(
        body: HistoryScreen(api: api, play: (id) async => throw const ApiException(404, 'audio_not_cached')),
      ),
    ));
    await tester.pumpAndSettle();
    expect(find.text('Máy chủ chưa bật lịch sử'), findsOneWidget);

    disabled = false;
    await tester.enterText(find.byKey(const Key('search')), '');
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Bốn'));
    await tester.pumpAndSettle();
    expect(find.text('Câu này không còn âm thanh'), findsOneWidget);
  });

  testWidgets('a search submitted during an in-flight load is not dropped', (tester) async {
    final first = Completer<http.Response>();
    final api = ApiClient(testConnection, client: MockClient((r) async {
      if (r.url.queryParameters['q'] == 'hai') {
        return jsonResponse({
          'items': [utteranceJson(id: 2, src: 'Hai', tgt: 'Two')],
          'next': null,
        });
      }
      return first.future;
    }));
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(body: HistoryScreen(api: api, play: (id) async {})),
    ));
    await tester.pump();

    await tester.enterText(find.byKey(const Key('search')), 'hai');
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
    expect(find.text('Hai'), findsOneWidget);

    first.complete(jsonResponse({
      'items': [utteranceJson(id: 3, src: 'Ba', tgt: 'Three')],
      'next': null,
    }));
    await tester.pumpAndSettle();
    expect(find.text('Hai'), findsOneWidget);
    expect(find.text('Ba'), findsNothing);
  });

  testWidgets('shows language names instead of codes', (tester) async {
    final api = ApiClient(testConnection, client: MockClient((r) async => jsonResponse({
          'items': [utteranceJson(id: 5, src: '안녕하세요', tgt: 'Xin chào', srcLang: 'ko', tgtLang: 'vi')],
          'next': null,
        })));
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(body: HistoryScreen(api: api, play: (id) async {})),
    ));
    await tester.pumpAndSettle();
    expect(find.textContaining('Tiếng Hàn → Tiếng Việt'), findsOneWidget);
    expect(find.textContaining('KO → VI'), findsNothing);
  });
}
