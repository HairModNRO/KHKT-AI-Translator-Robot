import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'push_topics.dart';

String utteranceTopic(String robotId) => '$robotId-cau';
String statusTopic(String robotId) => '$robotId-ketnoi';

class PushSettings extends ChangeNotifier {
  PushSettings(this._topics, [FlutterSecureStorage? storage]) : _storage = storage ?? const FlutterSecureStorage();

  static const _key = 'push_per_sentence';

  final PushTopics _topics;
  final FlutterSecureStorage _storage;
  bool _perSentence = true;

  bool get perSentence => _perSentence;

  Future<void> load() async {
    _perSentence = await _storage.read(key: _key) != 'false';
    notifyListeners();
  }

  Future<bool> apply(String robotId) async {
    try {
      if (!await _topics.requestPermission()) return false;
      await _topics.subscribe(statusTopic(robotId));
      await _sentence(robotId);
      return true;
    } on Exception {
      return false;
    }
  }

  Future<bool> setPerSentence(bool value, String robotId) async {
    _perSentence = value;
    notifyListeners();
    await _storage.write(key: _key, value: value ? 'true' : 'false');
    try {
      await _sentence(robotId);
      return true;
    } on Exception {
      return false;
    }
  }

  Future<void> _sentence(String robotId) =>
      _perSentence ? _topics.subscribe(utteranceTopic(robotId)) : _topics.unsubscribe(utteranceTopic(robotId));
}
