import 'dart:typed_data';

import 'package:flutter/services.dart';

class Transcript {
  const Transcript(this.text, this.lang);

  final String text;
  final String lang;
}

class OfflineStatus {
  const OfflineStatus({
    required this.speechVi,
    required this.speechEn,
    required this.translation,
    required this.voiceVi,
    required this.voiceEn,
    this.speechViEngine = '',
    this.speechEnEngine = '',
  });

  factory OfflineStatus.fromMap(Map<Object?, Object?> m) => OfflineStatus(
        speechVi: m['speech_vi'] as String? ?? 'unsupported',
        speechEn: m['speech_en'] as String? ?? 'unsupported',
        translation: m['translation'] as String? ?? 'unsupported',
        voiceVi: m['voice_vi'] as bool? ?? false,
        voiceEn: m['voice_en'] as bool? ?? false,
        speechViEngine: m['speech_vi_engine'] as String? ?? '',
        speechEnEngine: m['speech_en_engine'] as String? ?? '',
      );

  final String speechVi;
  final String speechEn;
  final String translation;
  final bool voiceVi;
  final bool voiceEn;
  final String speechViEngine;
  final String speechEnEngine;

  bool get ready =>
      speechVi == 'installed' && speechEn == 'installed' && translation == 'installed' && voiceVi && voiceEn;
}

class OfflineMissing implements Exception {
  const OfflineMissing(this.message);

  final String message;

  @override
  String toString() => 'offline-missing: $message';
}

abstract class OfflineEngine {
  Future<OfflineStatus> status();
  Future<void> install(String what);
  Future<Transcript> transcribe(Int16List pcm, List<String> langs);
  Future<String> translate(String text, String from, String to);
  Future<Int16List> speak(String text, String lang);
  Future<String?> lookup(String norm, String src);
  Future<String> phrasebookPath();
  Future<int> phrasebookCount();
  Future<void> keepAwake(bool on);
  Future<void> recordStart();
  Future<Int16List> recordStop();
  Future<void> play(Int16List pcm);
}

Uint8List pcmToBytes(Int16List pcm) {
  final out = ByteData(pcm.length * 2);
  for (var i = 0; i < pcm.length; i++) {
    out.setInt16(i * 2, pcm[i], Endian.little);
  }
  return out.buffer.asUint8List();
}

Int16List bytesToPcm(Uint8List bytes) {
  final data = ByteData.sublistView(bytes);
  final out = Int16List(bytes.length ~/ 2);
  for (var i = 0; i < out.length; i++) {
    out[i] = data.getInt16(i * 2, Endian.little);
  }
  return out;
}

class ChannelOfflineEngine implements OfflineEngine {
  ChannelOfflineEngine([MethodChannel? channel]) : _channel = channel ?? const MethodChannel('robot/offline');

  final MethodChannel _channel;

  Future<T?> _call<T>(String method, [Map<String, Object?>? args]) async {
    try {
      return await _channel.invokeMethod<T>(method, args);
    } on PlatformException catch (e) {
      if (e.code == 'missing') throw OfflineMissing(e.message ?? '');
      rethrow;
    }
  }

  @override
  Future<OfflineStatus> status() async =>
      OfflineStatus.fromMap(await _call<Map<Object?, Object?>>('status') ?? const {});

  @override
  Future<void> install(String what) => _call<void>('install', {'what': what});

  @override
  Future<Transcript> transcribe(Int16List pcm, List<String> langs) async {
    final r = await _call<Map<Object?, Object?>>('transcribe', {'pcm': pcmToBytes(pcm), 'langs': langs}) ?? const {};
    return Transcript(r['text'] as String? ?? '', r['lang'] as String? ?? langs.first);
  }

  @override
  Future<String> translate(String text, String from, String to) async =>
      await _call<String>('translate', {'text': text, 'from': from, 'to': to}) ?? '';

  @override
  Future<Int16List> speak(String text, String lang) async =>
      bytesToPcm(await _call<Uint8List>('speak', {'text': text, 'lang': lang}) ?? Uint8List(0));

  @override
  Future<String?> lookup(String norm, String src) => _call<String>('lookup', {'norm': norm, 'src': src});

  @override
  Future<String> phrasebookPath() async => await _call<String>('phrasebookPath') ?? '';

  @override
  Future<int> phrasebookCount() async => await _call<int>('phrasebookCount') ?? 0;

  @override
  Future<void> keepAwake(bool on) => _call<void>('keepAwake', {'on': on});

  @override
  Future<void> recordStart() => _call<void>('recordStart');

  @override
  Future<Int16List> recordStop() async => bytesToPcm(await _call<Uint8List>('recordStop') ?? Uint8List(0));

  @override
  Future<void> play(Int16List pcm) => _call<void>('play', {'pcm': pcmToBytes(pcm)});
}
