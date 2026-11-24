import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:translator/api/api_client.dart';
import 'package:translator/offline/phrasebook_downloader.dart';

import 'helpers.dart';

void main() {
  test('downloads to the engine path with the app key and returns the count', () async {
    final dir = await Directory.systemTemp.createTemp('pb');
    final engine = FakeOfflineEngine()
      ..path = '${dir.path}/phrasebook.db'
      ..count = 250000;
    late http.Request seen;
    final d = PhrasebookDownloader(testConnection, engine, client: MockClient((r) async {
      seen = r;
      return http.Response.bytes([1, 2, 3], 200);
    }));
    expect(await d.download(), 250000);
    expect(seen.url.toString(), 'http://vps:14445/api/offline/phrasebook');
    expect(seen.headers['X-App-Key'], 'k1');
    expect(await File(engine.path).readAsBytes(), [1, 2, 3]);
    expect(File('${engine.path}.part').existsSync(), isFalse);
    await dir.delete(recursive: true);
  });

  test('404 throws ApiException and leaves no file', () async {
    final dir = await Directory.systemTemp.createTemp('pb');
    final engine = FakeOfflineEngine()..path = '${dir.path}/phrasebook.db';
    final d = PhrasebookDownloader(testConnection, engine,
        client: MockClient((r) async => jsonResponse({'error': 'phrasebook_missing'}, 404)));
    await expectLater(d.download(), throwsA(isA<ApiException>().having((e) => e.error, 'error', 'phrasebook_missing')));
    expect(File(engine.path).existsSync(), isFalse);
    expect(File('${engine.path}.part').existsSync(), isFalse);
    await dir.delete(recursive: true);
  });

  test('stream error mid-download throws ApiException(0) and leaves no files', () async {
    final dir = await Directory.systemTemp.createTemp('pb');
    final engine = FakeOfflineEngine()..path = '${dir.path}/phrasebook.db';
    final d = PhrasebookDownloader(testConnection, engine, client: MockClient.streaming((r, body) async {
      final c = StreamController<List<int>>();
      c.add([1, 2]);
      Future<void>.delayed(const Duration(milliseconds: 20), () {
        c.addError(const SocketException('cut'));
        c.close();
      });
      return http.StreamedResponse(c.stream, 200);
    }));
    await expectLater(d.download(), throwsA(isA<ApiException>().having((e) => e.status, 'status', 0)));
    expect(File(engine.path).existsSync(), isFalse);
    expect(File('${engine.path}.part').existsSync(), isFalse);
    await dir.delete(recursive: true);
  });
}
