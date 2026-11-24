import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:translator/offline/offline_engine.dart';
import 'package:translator/offline/offline_pipeline.dart';
import 'package:translator/offline/robot_server.dart';

import 'helpers.dart';

class Robot {
  Robot(this.ws) {
    ws.listen(_messages.add, onDone: _messages.close);
  }

  final WebSocket ws;
  final _messages = StreamController<dynamic>();
  late final StreamIterator<dynamic> _it = StreamIterator(_messages.stream);

  static Future<Robot> connect(RobotServer s) async =>
      Robot(await WebSocket.connect('ws://127.0.0.1:${s.port}/ws/robot?id=robot-01'));

  void send(Map<String, Object?> m) => ws.add(jsonEncode(m));

  Future<dynamic> next() async {
    final ok = await _it.moveNext().timeout(const Duration(seconds: 5));
    if (!ok) throw StateError('closed');
    return _it.current;
  }

  Future<Map<String, dynamic>> nextJson() async {
    while (true) {
      final m = await next();
      if (m is String) return jsonDecode(m) as Map<String, dynamic>;
    }
  }

  Future<List<dynamic>> untilIdle() async {
    final out = <dynamic>[];
    while (true) {
      final m = await next();
      out.add(m);
      if (m is String && (jsonDecode(m) as Map<String, dynamic>)['state'] == 'idle') return out;
    }
  }
}

void main() {
  late FakeOfflineEngine engine;
  late RobotServer server;
  final results = <OfflineResult>[];

  setUp(() async {
    results.clear();
    engine = FakeOfflineEngine();
    server = RobotServer(OfflinePipeline(engine),
        port: 0, address: InternetAddress.loopbackIPv4, onUtterance: (r, ms) => results.add(r));
    await server.start();
  });

  tearDown(() => server.stop());

  test('hello gets config, one utterance streams ADPCM back', () async {
    final robot = await Robot.connect(server);
    robot.send({'type': 'hello', 'fw': 't', 'codec': 'ima-adpcm', 'buf': 0, 'boot': 'b'});
    expect(await robot.nextJson(), {'type': 'config', 'volume': 75, 'dir': 'auto', 'denoise': false});
    expect(server.connected.value, isTrue);

    robot.send({'type': 'start'});
    expect(await robot.nextJson(), {'type': 'state', 'state': 'listening'});
    robot.ws.add(Uint8List(800));
    robot.send({'type': 'end'});
    final msgs = await robot.untilIdle();

    final texts = msgs.whereType<String>().map((m) => jsonDecode(m) as Map<String, dynamic>).toList();
    expect(texts.map((m) => m['state'] ?? m['type']).toList(), ['translating', 'speaking', 'tts_start', 'tts_end', 'idle']);
    expect(texts[2], {'type': 'tts_start', 'rate': 16000, 'codec': 'ima-adpcm'});
    final audio = msgs.whereType<List<int>>().toList();
    expect(audio.length, 2);
    expect(audio.fold<int>(0, (n, b) => n + b.length), 512);
    expect(results.single.srcText, 'Xin chào');
    await robot.ws.close();
  });

  test('pcm robot gets pcm frames and no codec key', () async {
    final robot = await Robot.connect(server);
    robot.send({'type': 'hello', 'fw': 't'});
    await robot.nextJson();
    robot.send({'type': 'start'});
    await robot.nextJson();
    robot.ws.add(Uint8List(3200));
    robot.send({'type': 'end'});
    final msgs = await robot.untilIdle();
    final start = msgs.whereType<String>().map((m) => jsonDecode(m) as Map<String, dynamic>).firstWhere((m) => m['type'] == 'tts_start');
    expect(start, {'type': 'tts_start', 'rate': 16000});
    expect(msgs.whereType<List<int>>().fold<int>(0, (n, b) => n + b.length), 2048);
    await robot.ws.close();
  });

  test('start while processing answers busy', () async {
    engine.transcribeGate = Completer<void>();
    final robot = await Robot.connect(server);
    robot.send({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0});
    await robot.nextJson();
    robot.send({'type': 'start'});
    await robot.nextJson();
    robot.send({'type': 'end'});
    expect(await robot.nextJson(), {'type': 'state', 'state': 'translating'});
    robot.send({'type': 'start'});
    expect(await robot.nextJson(), {'type': 'error', 'msg': 'busy'});
    engine.transcribeGate!.complete();
    await robot.untilIdle();
    await robot.ws.close();
  });

  test('empty transcript sends no_speech then idle', () async {
    engine.transcript = const Transcript('', 'vi');
    final robot = await Robot.connect(server);
    robot.send({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0});
    await robot.nextJson();
    robot.send({'type': 'start'});
    await robot.nextJson();
    robot.send({'type': 'end'});
    final texts = (await robot.untilIdle()).whereType<String>().map((m) => jsonDecode(m) as Map<String, dynamic>).toList();
    expect(texts.map((m) => m['msg'] ?? m['state']).toList(), ['translating', 'no_speech', 'idle']);
    expect(results, isEmpty);
    await robot.ws.close();
  });

  test('missing pack sends offline-missing', () async {
    engine.translateError = const OfflineMissing('translation');
    final robot = await Robot.connect(server);
    robot.send({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0});
    await robot.nextJson();
    robot.send({'type': 'start'});
    await robot.nextJson();
    robot.send({'type': 'end'});
    final texts = (await robot.untilIdle()).whereType<String>().map((m) => jsonDecode(m) as Map<String, dynamic>).toList();
    expect(texts.where((m) => m['type'] == 'error').single['msg'], 'offline-missing');
    await robot.ws.close();
  });

  test('a new robot connection replaces the old one', () async {
    final first = await Robot.connect(server);
    first.send({'type': 'hello'});
    await first.nextJson();
    final second = await Robot.connect(server);
    second.send({'type': 'hello'});
    await second.nextJson();
    await expectLater(() async {
      while (true) {
        await first.next();
      }
    }(), throwsA(isA<StateError>()));
    expect(server.connected.value, isTrue);
    await second.ws.close();
    await Future<void>.delayed(const Duration(milliseconds: 100));
    expect(server.connected.value, isFalse);
  });

  test('replaced connection in-flight utterance does not call onUtterance', () async {
    engine.transcribeGate = Completer<void>();
    final first = await Robot.connect(server);
    first.send({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0});
    await first.nextJson();
    first.send({'type': 'start'});
    await first.nextJson();
    first.ws.add(Uint8List(800));
    first.send({'type': 'end'});
    expect(await first.nextJson(), {'type': 'state', 'state': 'translating'});
    final second = await Robot.connect(server);
    second.send({'type': 'hello'});
    await second.nextJson();
    engine.transcribeGate!.complete();
    await Future<void>.delayed(const Duration(milliseconds: 300));
    expect(results, isEmpty);
    await second.ws.close();
  });

  test('stop then start rebinds and accepts a new robot', () async {
    final first = await Robot.connect(server);
    first.send({'type': 'hello'});
    await first.nextJson();
    await server.stop();
    expect(server.connected.value, isFalse);
    await server.start();
    final second = await Robot.connect(server);
    second.send({'type': 'hello'});
    expect((await second.nextJson())['type'], 'config');
    expect(server.connected.value, isTrue);
    await second.ws.close();
  });

  test('a hung pipeline times out, reports timeout and goes idle', () async {
    final errors = <String>[];
    final hung = FakeOfflineEngine()..transcribeGate = Completer<void>();
    final s = RobotServer(OfflinePipeline(hung),
        port: 0, address: InternetAddress.loopbackIPv4, pipelineTimeout: const Duration(milliseconds: 200), onError: errors.add);
    await s.start();
    final robot = await Robot.connect(s);
    robot.send({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0});
    await robot.nextJson();
    robot.send({'type': 'start'});
    await robot.nextJson();
    robot.send({'type': 'end'});
    final texts = (await robot.untilIdle()).whereType<String>().map((m) => jsonDecode(m) as Map<String, dynamic>).toList();
    expect(texts.map((m) => m['msg'] ?? m['state']).toList(), ['translating', 'timeout', 'idle']);
    expect(errors, ['timeout']);
    robot.send({'type': 'start'});
    expect(await robot.nextJson(), {'type': 'state', 'state': 'listening'});
    await robot.ws.close();
    await s.stop();
  });

  test('missing pack is reported through onError', () async {
    final errors = <String>[];
    engine.translateError = const OfflineMissing('translation');
    final s = RobotServer(OfflinePipeline(engine), port: 0, address: InternetAddress.loopbackIPv4, onError: errors.add);
    await s.start();
    final robot = await Robot.connect(s);
    robot.send({'type': 'hello', 'codec': 'ima-adpcm', 'buf': 0});
    await robot.nextJson();
    robot.send({'type': 'start'});
    await robot.nextJson();
    robot.send({'type': 'end'});
    await robot.untilIdle();
    expect(errors, ['offline-missing']);
    await robot.ws.close();
    await s.stop();
  });

  test('other paths get 404', () async {
    final client = HttpClient();
    final req = await client.get('127.0.0.1', server.port, '/health');
    final res = await req.close();
    expect(res.statusCode, 404);
    client.close();
  });
}
