import 'dart:async';
import 'dart:io';

import 'package:just_audio/just_audio.dart';

import '../api/api_client.dart';

class HistoryPlayer {
  HistoryPlayer(this.api);

  final ApiClient api;
  final AudioPlayer _player = AudioPlayer();

  Future<void> play(int id) async {
    final bytes = await api.historyAudio(id);
    await _player.stop();
    final file = File('${Directory.systemTemp.path}/history.wav');
    await file.writeAsBytes(bytes, flush: true);
    await _player.setFilePath(file.path);
    unawaited(_player.play());
  }

  void dispose() => unawaited(_player.dispose());
}
