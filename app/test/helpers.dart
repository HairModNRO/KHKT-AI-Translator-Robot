import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;
import 'package:translator/api/connection.dart';
import 'package:translator/live/live_events.dart';
import 'package:translator/push/push_topics.dart';

const testConnection = Connection('http://vps:14445', 'k1');

http.Response jsonResponse(Object body, [int status = 200]) => http.Response.bytes(
      utf8.encode(jsonEncode(body)),
      status,
      headers: {'content-type': 'application/json; charset=utf-8'},
    );

Map<String, dynamic> utteranceJson({
  int? id,
  String src = 'Xin chào',
  String tgt = 'Hello',
  String robot = 'robot-01',
}) =>
    {
      'id': ?id,
      'robot': robot,
      'at': '2026-11-23T10:00:00.1234567+00:00',
      'srcLang': 'vi',
      'srcText': src,
      'tgtLang': 'en',
      'tgtText': tgt,
      'route': 'openrouter',
      'audioMs': 1200,
    };

class FakeConnector {
  final uris = <Uri>[];
  final controllers = <StreamController<String>>[];
  int closed = 0;

  LiveSocket call(Uri uri) {
    uris.add(uri);
    final controller = StreamController<String>();
    controllers.add(controller);
    return LiveSocket(controller.stream, Future<void>.value(), () async {
      closed++;
    });
  }
}

class FakePushTopics implements PushTopics {
  FakePushTopics({this.granted = true});

  final bool granted;
  final calls = <String>[];
  bool fail = false;

  @override
  Future<bool> requestPermission() async {
    calls.add('permission');
    return granted;
  }

  @override
  Future<void> subscribe(String topic) async {
    if (fail) throw Exception('offline');
    calls.add('+$topic');
  }

  @override
  Future<void> unsubscribe(String topic) async {
    if (fail) throw Exception('offline');
    calls.add('-$topic');
  }
}
