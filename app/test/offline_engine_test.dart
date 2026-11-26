import 'dart:typed_data';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/offline/offline_engine.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  const channel = MethodChannel('robot/offline');
  final calls = <MethodCall>[];

  void handle(Future<Object?> Function(MethodCall call) h) {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, (call) {
      calls.add(call);
      return h(call);
    });
  }

  setUp(calls.clear);
  tearDown(() => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, null));

  test('transcribe sends pcm bytes and parses the result', () async {
    handle((call) async => {'text': 'xin chào', 'lang': 'vi'});
    final t = await ChannelOfflineEngine().transcribe(Int16List.fromList([1, -2]), ['vi', 'en']);
    expect(t.text, 'xin chào');
    expect(t.lang, 'vi');
    final args = calls.single.arguments as Map<Object?, Object?>;
    expect(calls.single.method, 'transcribe');
    expect(args['pcm'], Uint8List.fromList([1, 0, 254, 255]));
    expect(args['langs'], ['vi', 'en']);
  });

  test('speak returns pcm samples', () async {
    handle((call) async => Uint8List.fromList([1, 0, 254, 255]));
    expect(await ChannelOfflineEngine().speak('hello', 'en'), [1, -2]);
    expect(calls.single.arguments, {'text': 'hello', 'lang': 'en'});
  });

  test('translate, lookup and count pass arguments', () async {
    handle((call) async => switch (call.method) {
          'translate' => 'Hello',
          'lookup' => null,
          'phrasebookCount' => 250000,
          _ => null,
        });
    final e = ChannelOfflineEngine();
    expect(await e.translate('Xin chào', 'vi', 'en'), 'Hello');
    expect(await e.lookup('xin chào', 'vi'), isNull);
    expect(await e.phrasebookCount(), 250000);
    expect(calls[0].arguments, {'text': 'Xin chào', 'from': 'vi', 'to': 'en'});
    expect(calls[1].arguments, {'norm': 'xin chào', 'src': 'vi'});
  });

  test('status parses into OfflineStatus', () async {
    handle((call) async => {'speech_vi': 'installed', 'speech_en': 'supported', 'translation': 'installed', 'voice_vi': true, 'voice_en': true});
    final s = await ChannelOfflineEngine().status();
    expect(s.speechVi, 'installed');
    expect(s.speechEn, 'supported');
    expect(s.speechViEngine, '');
    expect(s.ready, isFalse);
  });

  test('status carries the speech engine used per language', () async {
    handle((call) async => {
          'speech_vi': 'installed',
          'speech_en': 'installed',
          'speech_vi_engine': 'dictation',
          'speech_en_engine': 'speech',
          'translation': 'installed',
          'voice_vi': true,
          'voice_en': true,
        });
    final s = await ChannelOfflineEngine().status();
    expect(s.speechViEngine, 'dictation');
    expect(s.speechEnEngine, 'speech');
    expect(s.ready, isTrue);
  });

  test('missing pack becomes OfflineMissing', () async {
    handle((call) async => throw PlatformException(code: 'missing', message: 'translation'));
    expect(() => ChannelOfflineEngine().translate('a', 'vi', 'en'), throwsA(isA<OfflineMissing>()));
  });
}
