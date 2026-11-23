import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/push/push_settings.dart';

import 'helpers.dart';

void main() {
  setUp(() => FlutterSecureStorage.setMockInitialValues({}));

  test('default subscribes connection and sentence topics', () async {
    final topics = FakePushTopics();
    final s = PushSettings(topics);
    await s.load();
    expect(s.perSentence, isTrue);
    expect(await s.apply('robot-01'), isTrue);
    expect(topics.calls, ['permission', '+robot-01-ketnoi', '+robot-01-cau']);
  });

  test('switching off unsubscribes only the sentence topic and is remembered', () async {
    final topics = FakePushTopics();
    final s = PushSettings(topics);
    await s.load();
    expect(await s.setPerSentence(false, 'robot-01'), isTrue);
    expect(topics.calls.last, '-robot-01-cau');

    final again = FakePushTopics();
    final reloaded = PushSettings(again);
    await reloaded.load();
    expect(reloaded.perSentence, isFalse);
    await reloaded.apply('robot-01');
    expect(again.calls, ['permission', '+robot-01-ketnoi', '-robot-01-cau']);
  });

  test('denied permission subscribes nothing', () async {
    final topics = FakePushTopics(granted: false);
    final s = PushSettings(topics);
    await s.load();
    expect(await s.apply('robot-01'), isFalse);
    expect(topics.calls, ['permission']);
  });

  test('subscribe failure reports false but keeps the preference', () async {
    final topics = FakePushTopics()..fail = true;
    final s = PushSettings(topics);
    await s.load();
    expect(await s.apply('robot-01'), isFalse);
    expect(await s.setPerSentence(false, 'robot-01'), isFalse);
    expect(s.perSentence, isFalse);
  });
}
