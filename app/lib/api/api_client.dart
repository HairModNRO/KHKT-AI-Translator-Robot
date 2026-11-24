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
        (409, _) => 'Robot đang bận, thử lại sau',
        (400, 'lang_unsupported') => 'Ngôn ngữ này chưa đọc được ở chế độ hiện tại',
        (400, 'target_invalid') => 'Ngôn ngữ của khách không hợp lệ',
        (400, 'direction_invalid') => 'Chiều dịch không hợp lệ',
        (503, 'offline') => 'Cần Internet',
        (400, 'pair_invalid') => 'Hai ngôn ngữ phải khác nhau',
        (400, 'text_invalid') => 'Câu phải từ 1 đến 500 ký tự',
        _ => error.isEmpty ? 'Lỗi máy chủ ($status)' : 'Lỗi máy chủ ($status $error)',
      };

  @override
  String toString() => message;
}

class ApiClient {
  ApiClient(this.connection, {http.Client? client}) : _client = client ?? http.Client();

  static const timeout = Duration(seconds: 10);
  static const speakTimeout = Duration(seconds: 45);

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

  Future<RobotSettings> putSettings(String id,
      {int? volume, String? direction, String? target, String? pairA, String? pairB}) async {
    final body = jsonEncode({
      'volume': ?volume,
      'direction': ?direction,
      'target': ?target,
      'pairA': ?pairA,
      'pairB': ?pairB,
    });
    return RobotSettings.fromJson(
        await _json(() => _client.put(connection.api('/api/robots/$id/settings'), headers: _jsonHeaders, body: body)));
  }

  Future<TextResult> speakText(String id, String text) async => TextResult.fromJson(await _json(
      () => _client.post(connection.api('/api/robots/$id/text'), headers: _jsonHeaders, body: jsonEncode({'text': text})),
      speakTimeout));

  void close() => _client.close();

  Future<Map<String, dynamic>> _json(Future<http.Response> Function() request, [Duration limit = timeout]) async =>
      jsonDecode(utf8.decode((await _send(request, limit)).bodyBytes)) as Map<String, dynamic>;

  Future<http.Response> _send(Future<http.Response> Function() request, [Duration limit = timeout]) async {
    final http.Response r;
    try {
      r = await request().timeout(limit);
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
