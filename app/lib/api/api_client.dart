import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import 'connection.dart';
import 'models.dart';

class ApiException implements Exception {
  const ApiException(this.status, this.error);

  final int status;
  final String error;

  String get message => switch ((status, error)) {
        (0, _) => 'Không kết nối được máy chủ',
        (401, _) => 'Sai khoá ứng dụng',
        (503, 'app_key_missing') => 'Máy chủ chưa đặt khoá ứng dụng',
        (503, 'history_disabled') => 'Máy chủ chưa bật lịch sử',
        (404, 'robot_offline') => 'Robot đang ngoại tuyến',
        (404, 'audio_not_cached') => 'Câu này không còn âm thanh',
        (409, _) => 'Robot đang bận',
        (400, 'text_empty') => 'Chưa nhập câu',
        (400, 'text_too_long') => 'Câu quá dài',
        (400, 'lang_unsupported') => 'Ngôn ngữ này chưa đọc được ở chế độ hiện tại',
        (400, 'target_invalid') => 'Ngôn ngữ của khách không hợp lệ',
        (400, 'direction_invalid') => 'Chiều dịch không hợp lệ',
        _ => error.isEmpty ? 'Lỗi máy chủ ($status)' : 'Lỗi máy chủ ($status $error)',
      };

  @override
  String toString() => message;
}

class ApiClient {
  ApiClient(this.connection, {http.Client? client}) : _client = client ?? http.Client();

  static const timeout = Duration(seconds: 10);

  final Connection connection;
  final http.Client _client;

  Map<String, String> get _headers => {'X-App-Key': connection.key};

  Map<String, String> get _jsonHeaders => {..._headers, 'Content-Type': 'application/json'};

  Future<RobotInfo> getRobot(String id) async =>
      RobotInfo.fromJson(await _json(() => _client.get(connection.api('/api/robots/$id'), headers: _headers)));

  Future<HistoryPage> history({String? robot, String? q, int? before, int limit = 30}) async {
    final search = q?.trim() ?? '';
    final query = <String, String>{
      'limit': '$limit',
      'robot': ?robot,
      if (search.isNotEmpty) 'q': search,
      if (before != null) 'before': '$before',
    };
    return HistoryPage.fromJson(await _json(() => _client.get(connection.api('/api/history', query), headers: _headers)));
  }

  Future<Uint8List> historyAudio(int id) async =>
      (await _send(() => _client.get(connection.api('/api/history/$id/audio'), headers: _headers))).bodyBytes;

  Future<({int volume, String direction, String target})> putSettings(String id,
      {int? volume, String? direction, String? target}) async {
    final body = jsonEncode({
      'volume': ?volume,
      'direction': ?direction,
      'target': ?target,
    });
    final j = await _json(() => _client.put(connection.api('/api/robots/$id/settings'), headers: _jsonHeaders, body: body));
    return (volume: j['volume'] as int, direction: j['direction'] as String, target: j['target'] as String? ?? 'en');
  }

  Future<void> say(String id, String text, String lang) async {
    final body = jsonEncode({'text': text, 'lang': lang});
    await _send(() => _client.post(connection.api('/api/robots/$id/say'), headers: _jsonHeaders, body: body));
  }

  void close() => _client.close();

  Future<Map<String, dynamic>> _json(Future<http.Response> Function() request) async =>
      jsonDecode(utf8.decode((await _send(request)).bodyBytes)) as Map<String, dynamic>;

  Future<http.Response> _send(Future<http.Response> Function() request) async {
    final http.Response r;
    try {
      r = await request().timeout(timeout);
    } on Exception {
      throw const ApiException(0, 'network');
    }
    if (r.statusCode >= 200 && r.statusCode < 300) return r;
    var error = '';
    try {
      final body = jsonDecode(utf8.decode(r.bodyBytes));
      if (body is Map<String, dynamic> && body['error'] is String) error = body['error'] as String;
    } on FormatException {
      error = '';
    }
    throw ApiException(r.statusCode, error);
  }
}
