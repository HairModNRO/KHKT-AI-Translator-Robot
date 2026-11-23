import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:translator/live/live_events.dart';

import 'helpers.dart';

Future<void> settle([int ms = 5]) => Future<void>.delayed(Duration(milliseconds: ms));

void main() {
  test('connects to /ws/app with the key and is connected once ready', () async {
    final fake = FakeConnector();
    final live = LiveEvents(testConnection, connector: fake.call)..start();
    await settle();
    expect(fake.uris.single.toString(), 'ws://vps:14445/ws/app?key=k1');
    expect(live.connected, isTrue);
    live.dispose();
  });

  test('state and utterance events update the model, other robots ignored', () async {
    final fake = FakeConnector();
    final live = LiveEvents(testConnection, connector: fake.call)..start();
    final socket = fake.controllers.single;
    socket.add(jsonEncode({'type': 'state', 'robot': 'robot-01', 'online': true, 'state': 'listening', 'fw': '1.0', 'boot': 'b1'}));
    socket.add(jsonEncode({
      'type': 'utterance',
      ...utteranceJson(src: 'Một'),
      'times': {'pre': 1, 'stt': 2, 'mt': 3, 'tts': 4},
      'cost': 0.0002,
    }));
    socket.add(jsonEncode({'type': 'utterance', ...utteranceJson(src: 'Hai')}));
    socket.add(jsonEncode({'type': 'utterance', ...utteranceJson(src: 'Khác', robot: 'robot-02')}));
    socket.add('khong phai json');
    await settle();
    expect(live.status?.online, isTrue);
    expect(live.status?.state, 'listening');
    expect(live.items.map((u) => u.srcText), ['Hai', 'Một']);
    expect(live.items.last.totalMs, 10);
    expect(live.items.last.cost, 0.0002);
    live.dispose();
  });

  test('reconnects after the socket closes and stops after dispose', () async {
    final fake = FakeConnector();
    final live = LiveEvents(testConnection, connector: fake.call, retryDelay: const Duration(milliseconds: 50))..start();
    await settle();
    await fake.controllers.single.close();
    await settle();
    expect(live.connected, isFalse);
    expect(fake.closed, 1);
    await settle(120);
    expect(fake.uris.length, 2);
    expect(live.connected, isTrue);
    live.dispose();
    await fake.controllers.last.close();
    await settle(120);
    expect(fake.uris.length, 2);
  });

  test('malformed events are dropped without changing state', () async {
    final fake = FakeConnector();
    final live = LiveEvents(testConnection, connector: fake.call)..start();
    final socket = fake.controllers.single;
    socket.add(jsonEncode({'type': 'utterance', 'robot': 'robot-01', 'srcText': 5}));
    socket.add(jsonEncode({'type': 'state', 'robot': 'robot-01', 'online': 'x', 'state': 3}));
    socket.add(jsonEncode({'type': 'utterance', ...utteranceJson(src: 'Tot')}));
    await settle();
    expect(live.items.map((u) => u.srcText), ['Tot']);
    expect(live.status, isNull);
    live.dispose();
  });

  test('retry delay doubles up to the cap and resets after a successful open', () async {
    final fake = FakeConnector();
    final live = LiveEvents(
      testConnection,
      connector: (uri) {
        final socket = fake.call(uri);
        if (fake.uris.length > 3) return socket;
        return LiveSocket(socket.stream, Future<void>.error(StateError('x')), socket.close);
      },
      retryDelay: const Duration(milliseconds: 10),
      maxRetryDelay: const Duration(milliseconds: 30),
    )..start();
    await settle();
    expect(live.currentRetryDelay, const Duration(milliseconds: 20));
    await settle(40);
    expect(live.currentRetryDelay, const Duration(milliseconds: 30));
    await settle(60);
    expect(fake.uris.length, greaterThanOrEqualTo(4));
    expect(live.connected, isTrue);
    expect(live.currentRetryDelay, const Duration(milliseconds: 10));
    live.dispose();
  });
}
