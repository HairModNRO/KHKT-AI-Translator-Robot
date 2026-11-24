import 'dart:typed_data';

import 'offline_engine.dart';
import 'phrase_text.dart';

class OfflineResult {
  const OfflineResult({
    required this.srcLang,
    required this.srcText,
    required this.tgtLang,
    required this.tgtText,
    required this.route,
    required this.tts,
    required this.sttMs,
    required this.mtMs,
    required this.ttsMs,
  });

  final String srcLang;
  final String srcText;
  final String tgtLang;
  final String tgtText;
  final String route;
  final Int16List tts;
  final int sttMs;
  final int mtMs;
  final int ttsMs;

  bool get noSpeech => srcText.isEmpty;
}

class OfflinePipeline {
  OfflinePipeline(this.engine);

  final OfflineEngine engine;

  static List<String> languagesFor(String direction) => switch (direction) {
        'vi-en' || 'from-vi' => const ['vi'],
        'en-vi' || 'to-vi' => const ['en'],
        _ => const ['vi', 'en'],
      };

  Future<OfflineResult> run(Int16List pcm, String direction) async {
    final sw = Stopwatch()..start();
    final langs = languagesFor(direction);
    final heard = await engine.transcribe(pcm, langs);
    final sttMs = sw.elapsedMilliseconds;
    final text = heard.text.trim();
    final src = heard.lang == 'en' ? 'en' : 'vi';
    final tgt = src == 'vi' ? 'en' : 'vi';
    if (text.isEmpty) {
      return OfflineResult(
          srcLang: src, srcText: '', tgtLang: tgt, tgtText: '', route: '', tts: Int16List(0), sttMs: sttMs, mtMs: 0, ttsMs: 0);
    }
    sw.reset();
    final norm = PhraseText.normalize(text);
    final hit = norm.isEmpty ? null : await engine.lookup(norm, src);
    final translated = hit ?? await engine.translate(text, src, tgt);
    final mtMs = sw.elapsedMilliseconds;
    sw.reset();
    final tts = await engine.speak(translated, tgt);
    return OfflineResult(
      srcLang: src,
      srcText: text,
      tgtLang: tgt,
      tgtText: translated,
      route: hit != null ? 'db-exact' : 'apple',
      tts: tts,
      sttMs: sttMs,
      mtMs: mtMs,
      ttsMs: sw.elapsedMilliseconds,
    );
  }
}
