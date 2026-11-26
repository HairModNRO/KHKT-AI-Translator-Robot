import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:translator/offline/offline_engine.dart';
import 'package:translator/offline/phrasebook_downloader.dart';
import 'package:translator/screens/offline_check_screen.dart';

import 'helpers.dart';

Future<FakeOfflineEngine> pumpScreen(WidgetTester tester, FakeOfflineEngine engine) async {
  final downloader = PhrasebookDownloader(testConnection, engine, client: MockClient((r) async => http.Response('', 500)));
  await tester.pumpWidget(MaterialApp(home: OfflineCheckScreen(engine: engine, downloader: downloader)));
  await tester.pumpAndSettle();
  return engine;
}

void main() {
  testWidgets('shows status rows and offers installs for missing packs', (tester) async {
    final engine = FakeOfflineEngine()
      ..statusValue = const OfflineStatus(
          speechVi: 'supported', speechEn: 'installed', translation: 'supported', voiceVi: true, voiceEn: false)
      ..count = 0;
    await pumpScreen(tester, engine);
    expect(find.text('Kiểm tra offline'), findsOneWidget);
    expect(find.text('Nghe tiếng Việt: chưa tải'), findsOneWidget);
    expect(find.text('Nghe tiếng Anh: sẵn sàng'), findsOneWidget);
    expect(find.text('Gói dịch Việt ↔ Anh: chưa tải'), findsOneWidget);
    expect(find.text('Giọng đọc Anh: không có'), findsOneWidget);
    expect(find.text('Kho câu: chưa tải'), findsOneWidget);
    expect(
        find.descendant(
            of: find.widgetWithText(ListTile, 'Nghe tiếng Việt: chưa tải'), matching: find.byKey(const Key('install-speech'))),
        findsOneWidget);
    expect(find.byKey(const Key('speech-vi-hint')), findsOneWidget);
    expect(find.byKey(const Key('voice-vi-hint')), findsNothing);
    await tester.tap(find.byKey(const Key('install-speech')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('install-translation')));
    await tester.pumpAndSettle();
    expect(engine.installs, ['speech', 'translation']);
  });

  testWidgets('names the fallback speech engine', (tester) async {
    final engine = FakeOfflineEngine()
      ..statusValue = const OfflineStatus(
          speechVi: 'installed',
          speechEn: 'installed',
          translation: 'installed',
          voiceVi: true,
          voiceEn: true,
          speechViEngine: 'dictation',
          speechEnEngine: 'speech');
    await pumpScreen(tester, engine);
    expect(find.text('Nghe tiếng Việt: sẵn sàng (bộ đọc chính tả)'), findsOneWidget);
    expect(find.text('Nghe tiếng Anh: sẵn sàng'), findsOneWidget);
    expect(find.byKey(const Key('speech-vi-hint')), findsNothing);
  });

  testWidgets('missing Vietnamese voice shows where to download it', (tester) async {
    final engine = FakeOfflineEngine()
      ..statusValue = const OfflineStatus(
          speechVi: 'installed', speechEn: 'supported', translation: 'installed', voiceVi: false, voiceEn: true);
    await pumpScreen(tester, engine);
    expect(find.text('Giọng đọc Việt: không có'), findsOneWidget);
    expect(find.byKey(const Key('voice-vi-hint')), findsOneWidget);
    expect(
        find.descendant(
            of: find.widgetWithText(ListTile, 'Nghe tiếng Anh: chưa tải'), matching: find.byKey(const Key('install-speech'))),
        findsOneWidget);
  });

  testWidgets('try-out records, transcribes, translates, speaks and plays', (tester) async {
    final engine = FakeOfflineEngine()..count = 250000;
    await pumpScreen(tester, engine);
    expect(find.text('Kho câu: 250000 câu'), findsOneWidget);
    await tester.tap(find.byKey(const Key('record')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('record')));
    await tester.pumpAndSettle();
    expect(engine.calls, ['recordStart', 'recordStop', 'transcribe', 'lookup:xin chào', 'translate:vi>en', 'speak:en', 'play']);
    expect(find.text('Xin chào'), findsOneWidget);
    expect(find.text('Hello'), findsOneWidget);
    expect(find.textContaining('vi → en'), findsOneWidget);
  });

  testWidgets('empty transcript shows nothing-heard message and stops after transcribe', (tester) async {
    final engine = FakeOfflineEngine()..transcript = const Transcript('', 'vi');
    await pumpScreen(tester, engine);
    await tester.tap(find.byKey(const Key('record')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('record')));
    await tester.pumpAndSettle();
    expect(find.textContaining('Không nghe được câu nào'), findsOneWidget);
    expect(engine.calls, ['recordStart', 'recordStop', 'transcribe']);
  });

  testWidgets('leaving the screen while recording stops the recorder', (tester) async {
    final engine = FakeOfflineEngine();
    final downloader = PhrasebookDownloader(testConnection, engine, client: MockClient((r) async => http.Response('', 500)));
    await tester.pumpWidget(MaterialApp(home: OfflineCheckScreen(engine: engine, downloader: downloader)));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('record')));
    await tester.pumpAndSettle();
    expect(engine.calls, ['recordStart']);
    await tester.pumpWidget(const MaterialApp(home: SizedBox()));
    await tester.pumpAndSettle();
    expect(engine.calls, contains('recordStop'));
  });

  testWidgets('install and download buttons are disabled while recording', (tester) async {
    final engine = FakeOfflineEngine()
      ..statusValue = const OfflineStatus(
          speechVi: 'supported', speechEn: 'supported', translation: 'supported', voiceVi: true, voiceEn: true);
    await pumpScreen(tester, engine);
    await tester.tap(find.byKey(const Key('record')));
    await tester.pumpAndSettle();
    expect(tester.widget<TextButton>(find.byKey(const Key('install-speech'))).onPressed, isNull);
    expect(tester.widget<TextButton>(find.byKey(const Key('install-translation'))).onPressed, isNull);
    expect(tester.widget<TextButton>(find.byKey(const Key('download-phrasebook'))).onPressed, isNull);
    expect(tester.widget<FilledButton>(find.byKey(const Key('record'))).onPressed, isNotNull);
  });
}
