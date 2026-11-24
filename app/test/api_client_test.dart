import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:translator/api/api_client.dart';
import 'package:translator/api/connection.dart';
import 'package:translator/api/models.dart';

import 'helpers.dart';

void main() {
  test('normalize adds http and strips trailing slashes', () {
    expect(Connection.normalize(' 15.235.204.230:14445/ '), 'http://15.235.204.230:14445');
    expect(Connection.normalize('https://a.b//'), 'https://a.b');
  });

  test('liveUri uses ws scheme, /ws/app and key query', () {
    expect(testConnection.liveUri.toString(), 'ws://vps:14445/ws/app?key=k1');
    expect(const Connection('https://a.b', 'x').liveUri.toString(), 'wss://a.b/ws/app?key=x');
  });

  test('getRobot sends the key header and parses the robot', () async {
    late http.Request seen;
    final api = ApiClient(testConnection, client: MockClient((r) async {
      seen = r;
      return jsonResponse({
        'id': 'robot-01',
        'online': true,
        'state': 'speaking',
        'volume': 70,
        'direction': 'from-vi',
        'target': 'ko',
        'fw': '1.2',
        'boot': 'b1',
      });
    }));
    final info = await api.getRobot('robot-01');
    expect(seen.url.toString(), 'http://vps:14445/api/robots/robot-01');
    expect(seen.headers['X-App-Key'], 'k1');
    expect(info.online, isTrue);
    expect(info.state, 'speaking');
    expect(info.volume, 70);
    expect(info.direction, 'from-vi');
    expect(info.target, 'ko');
    expect(info.fw, '1.2');
    expect(info.boot, 'b1');
  });

  test('history builds the query and parses items and cursor', () async {
    late http.Request seen;
    final api = ApiClient(testConnection, client: MockClient((r) async {
      seen = r;
      return jsonResponse({
        'items': [utteranceJson(id: 7)],
        'next': 7,
      });
    }));
    final page = await api.history(robot: 'robot-01', q: ' chào ', before: 9, limit: 2);
    expect(seen.url.path, '/api/history');
    expect(seen.url.queryParameters, {'limit': '2', 'robot': 'robot-01', 'q': 'chào', 'before': '9'});
    expect(page.next, 7);
    final item = page.items.single;
    expect(item.id, 7);
    expect(item.srcText, 'Xin chào');
    expect(item.tgtText, 'Hello');
    expect(item.totalMs, isNull);
    expect(item.at.toUtc().difference(DateTime.utc(2026, 11, 23, 10)).inMilliseconds, 123);
  });

  test('history omits empty search', () async {
    late http.Request seen;
    final api = ApiClient(testConnection, client: MockClient((r) async {
      seen = r;
      return jsonResponse({'items': [], 'next': null});
    }));
    final page = await api.history(q: '  ');
    expect(seen.url.queryParameters, {'limit': '30'});
    expect(page.items, isEmpty);
    expect(page.next, isNull);
  });

  test('server errors become ApiException with a Vietnamese message', () async {
    final api = ApiClient(testConnection, client: MockClient((r) async => jsonResponse({'error': 'busy'}, 409)));
    await expectLater(
      api.speakText('robot-01', 'hi'),
      throwsA(isA<ApiException>()
          .having((e) => e.status, 'status', 409)
          .having((e) => e.message, 'message', 'Robot đang bận, thử lại sau')),
    );
    final wrongKey = ApiClient(testConnection, client: MockClient((r) async => jsonResponse({'error': 'unauthorized'}, 401)));
    await expectLater(
      wrongKey.getRobot('robot-01'),
      throwsA(isA<ApiException>().having((e) => e.message, 'message', 'Sai khoá ứng dụng')),
    );
  });

  testWidgets('speakText waits past 10 s but other calls time out at 10 s', (tester) async {
    final api = ApiClient(testConnection, client: MockClient((r) async {
      await Future<void>.delayed(const Duration(seconds: 30));
      return r.url.path.endsWith('/text')
          ? jsonResponse({'sourceLang': 'vi', 'text': 'a', 'targetLang': 'en', 'translation': 'b'})
          : jsonResponse({'id': 'robot-01', 'online': true, 'state': 'idle', 'volume': 70, 'direction': 'auto', 'target': 'en', 'fw': '1', 'boot': 'b'});
    }));
    TextResult? spoken;
    Object? robotError;
    api.speakText('robot-01', 'a').then((v) => spoken = v);
    api.getRobot('robot-01').then<void>((_) {}, onError: (Object e) => robotError = e);
    await tester.pump(const Duration(seconds: 31));
    expect(robotError, isA<ApiException>().having((e) => e.status, 'status', 0));
    expect(spoken, isNotNull);
    expect(spoken!.translation, 'b');
  });

  test('settings errors have Vietnamese messages', () {
    expect(const ApiException(400, 'lang_unsupported').message, 'Ngôn ngữ này chưa đọc được ở chế độ hiện tại');
    expect(const ApiException(400, 'target_invalid').message, 'Ngôn ngữ của khách không hợp lệ');
    expect(const ApiException(400, 'direction_invalid').message, 'Chiều dịch không hợp lệ');
  });

  test('network failure becomes status 0', () async {
    final api = ApiClient(testConnection, client: MockClient((r) async => throw http.ClientException('down')));
    await expectLater(
      api.getRobot('robot-01'),
      throwsA(isA<ApiException>()
          .having((e) => e.status, 'status', 0)
          .having((e) => e.message, 'message', 'Không kết nối được máy chủ')),
    );
  });

  test('RobotInfo without target defaults to English', () {
    final info = RobotInfo.fromJson({'id': 'robot-01', 'online': true, 'state': 'idle', 'volume': 70, 'direction': 'auto'});
    expect(info.target, 'en');
  });

  test('putSettings sends JSON body', () async {
    final seen = <http.Request>[];
    final api = ApiClient(testConnection, client: MockClient((r) async {
      seen.add(r);
      return r.method == 'PUT'
          ? jsonResponse({'volume': 40, 'direction': 'to-vi', 'target': 'ko'})
          : jsonResponse({'ok': true, 'ms': 900});
    }));
    final s = await api.putSettings('robot-01', volume: 40, target: 'ko');
    expect(s.volume, 40);
    expect(s.direction, 'to-vi');
    expect(s.target, 'ko');
    expect(seen[0].method, 'PUT');
    expect(seen[0].url.path, '/api/robots/robot-01/settings');
    expect(jsonDecode(seen[0].body), {'volume': 40, 'target': 'ko'});
  });

  test('historyAudio returns the raw bytes', () async {
    late http.Request seen;
    final api = ApiClient(testConnection, client: MockClient((r) async {
      seen = r;
      return http.Response.bytes([82, 73, 70, 70], 200, headers: {'content-type': 'audio/wav'});
    }));
    expect(await api.historyAudio(5), [82, 73, 70, 70]);
    expect(seen.url.path, '/api/history/5/audio');
    expect(seen.headers['X-App-Key'], 'k1');
  });

  test('RobotSettings reads pair fields with defaults and knows Việt–Anh only modes', () {
    final s = RobotSettings.fromJson({'volume': 40, 'direction': 'pair', 'target': 'ko', 'pairA': 'ko', 'pairB': 'ja'});
    expect((s.volume, s.direction, s.target, s.pairA, s.pairB), (40, 'pair', 'ko', 'ko', 'ja'));
    expect(s.viEnOnly, isFalse);
    final d = RobotSettings.fromJson({'volume': 40, 'direction': 'auto'});
    expect((d.target, d.pairA, d.pairB), ('en', 'vi', 'en'));
    expect(d.viEnOnly, isTrue);
    expect(const RobotSettings(volume: 1, direction: 'from-vi', target: 'en').viEnOnly, isTrue);
    expect(const RobotSettings(volume: 1, direction: 'from-vi', target: 'ko').viEnOnly, isFalse);
    expect(const RobotSettings(volume: 1, direction: 'pair', pairA: 'en', pairB: 'vi').viEnOnly, isTrue);
    final info = RobotInfo.fromJson({'id': 'r', 'online': true, 'state': 'idle', 'volume': 70, 'direction': 'pair', 'pairA': 'zh', 'pairB': 'vi'});
    expect((info.settings.pairA, info.settings.pairB, info.settings.volume), ('zh', 'vi', 70));
  });

  test('putSettings sends the pair and speakText posts the text', () async {
    final seen = <http.Request>[];
    final api = ApiClient(testConnection, client: MockClient((r) async {
      seen.add(r);
      return r.method == 'PUT'
          ? jsonResponse({'volume': 40, 'direction': 'pair', 'target': 'en', 'pairA': 'ko', 'pairB': 'ja'})
          : jsonResponse({'sourceLang': 'vi', 'text': 'Xin chào', 'targetLang': 'ko', 'translation': '안녕하세요'});
    }));
    final s = await api.putSettings('robot-01', direction: 'pair', pairA: 'ko', pairB: 'ja');
    expect((s.direction, s.pairA, s.pairB), ('pair', 'ko', 'ja'));
    expect(jsonDecode(seen[0].body), {'direction': 'pair', 'pairA': 'ko', 'pairB': 'ja'});
    final r = await api.speakText('robot-01', 'Xin chào');
    expect(seen[1].method, 'POST');
    expect(seen[1].url.path, '/api/robots/robot-01/text');
    expect(jsonDecode(seen[1].body), {'text': 'Xin chào'});
    expect((r.sourceLang, r.text, r.targetLang, r.translation), ('vi', 'Xin chào', 'ko', '안녕하세요'));
  });

  test('new error messages', () {
    expect(const ApiException(409, 'busy').message, 'Robot đang bận, thử lại sau');
    expect(const ApiException(503, 'offline').message, 'Cần Internet');
    expect(const ApiException(400, 'pair_invalid').message, 'Hai ngôn ngữ phải khác nhau');
    expect(const ApiException(400, 'text_invalid').message, 'Câu phải từ 1 đến 500 ký tự');
  });
}
