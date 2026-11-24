import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:translator/offline/offline_engine.dart';
import 'package:translator/offline/offline_pipeline.dart';

import 'helpers.dart';

void main() {
  test('languagesFor understands legacy and new direction values', () {
    expect(OfflinePipeline.languagesFor('vi-en'), ['vi']);
    expect(OfflinePipeline.languagesFor('from-vi'), ['vi', 'en']);
    expect(OfflinePipeline.languagesFor('pair'), ['vi', 'en']);
    expect(OfflinePipeline.languagesFor('en-vi'), ['en']);
    expect(OfflinePipeline.languagesFor('to-vi'), ['en']);
    expect(OfflinePipeline.languagesFor('auto'), ['vi', 'en']);
  });

  test('apple route: transcribe, lookup miss, translate, speak', () async {
    final e = FakeOfflineEngine();
    final r = await OfflinePipeline(e).run(Int16List(16000), 'auto');
    expect(e.lastLangs, ['vi', 'en']);
    expect(e.calls, ['transcribe', 'lookup:xin chào', 'translate:vi>en', 'speak:en']);
    expect(r.srcLang, 'vi');
    expect(r.tgtLang, 'en');
    expect(r.srcText, 'Xin chào');
    expect(r.tgtText, 'Hello');
    expect(r.route, 'apple');
    expect(r.tts.length, 1024);
    expect(r.noSpeech, isFalse);
  });

  test('phrasebook hit skips translation', () async {
    final e = FakeOfflineEngine()
      ..transcript = const Transcript('How much is this?', 'en')
      ..lookupResult = 'Cái này bao nhiêu tiền?';
    final r = await OfflinePipeline(e).run(Int16List(100), 'auto');
    expect(e.calls, ['transcribe', 'lookup:how much is this', 'speak:vi']);
    expect(r.tgtText, 'Cái này bao nhiêu tiền?');
    expect(r.route, 'db-exact');
  });

  test('fixed direction listens to one language', () async {
    final e = FakeOfflineEngine()..transcript = const Transcript('Hello', 'en');
    await OfflinePipeline(e).run(Int16List(100), 'en-vi');
    expect(e.lastLangs, ['en']);
  });

  test('empty transcript is no speech and stops early', () async {
    final e = FakeOfflineEngine()..transcript = const Transcript('  ', 'vi');
    final r = await OfflinePipeline(e).run(Int16List(100), 'auto');
    expect(r.noSpeech, isTrue);
    expect(e.calls, ['transcribe']);
  });
}
