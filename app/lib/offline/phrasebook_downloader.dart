import 'dart:convert';
import 'dart:io';

import 'package:http/http.dart' as http;

import '../api/api_client.dart';
import '../api/connection.dart';
import 'offline_engine.dart';

class PhrasebookDownloader {
  PhrasebookDownloader(this.connection, this.engine, {http.Client? client}) : _client = client ?? http.Client();

  final Connection connection;
  final OfflineEngine engine;
  final http.Client _client;

  Future<int> download() async {
    final path = await engine.phrasebookPath();
    final part = File('$path.part');
    final request = http.Request('GET', connection.api('/api/offline/phrasebook'))
      ..headers['X-App-Key'] = connection.key;
    final http.StreamedResponse response;
    try {
      response = await _client.send(request).timeout(ApiClient.timeout);
    } on Exception {
      throw const ApiException(0, '');
    }
    if (response.statusCode != 200) {
      final body = await response.stream.bytesToString();
      var error = '';
      try {
        final decoded = jsonDecode(body);
        if (decoded is Map<String, dynamic>) error = decoded['error'] as String? ?? '';
      } on FormatException {
        error = '';
      }
      throw ApiException(response.statusCode, error);
    }
    IOSink? sink;
    try {
      sink = part.openWrite();
      await response.stream.pipe(sink);
      await part.rename(path);
    } on Object {
      if (sink == null) response.stream.drain<void>().ignore();
      if (part.existsSync()) part.deleteSync();
      throw const ApiException(0, '');
    }
    return engine.phrasebookCount();
  }
}
