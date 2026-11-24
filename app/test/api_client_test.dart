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
      api.say('robot-01', 'hi', 'en'),
      throwsA(isA<ApiException>()
          .having((e) => e.status, 'status', 409)
          .having((e) => e.message, 'message', 'Robot đang bận')),
    );
    final wrongKey = ApiClient(testConnection, client: MockClient((r) async => jsonResponse({'error': 'unauthorized'}, 401)));
    await expectLater(
      wrongKey.getRobot('robot-01'),
      throwsA(isA<ApiException>().having((e) => e.message, 'message', 'Sai khoá ứng dụng')),
    );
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

  test('putSettings and say send JSON bodies', () async {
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
    await api.say('robot-01', 'Xin chào', 'vi');
    expect(seen[1].method, 'POST');
    expect(seen[1].url.path, '/api/robots/robot-01/say');
    expect(jsonDecode(seen[1].body), {'text': 'Xin chào', 'lang': 'vi'});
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
}
