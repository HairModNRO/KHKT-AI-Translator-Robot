import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;
import 'package:translator/api/connection.dart';
import 'package:translator/ble/robot_ble.dart';
import 'package:translator/live/live_events.dart';
import 'package:translator/offline/offline_engine.dart';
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
  String srcLang = 'vi',
  String tgtLang = 'en',
}) =>
    {
      'id': ?id,
      'robot': robot,
      'at': '2026-11-23T10:00:00.1234567+00:00',
      'srcLang': srcLang,
      'srcText': src,
      'tgtLang': tgtLang,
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

class FakeRobotLink implements RobotLink {
  FakeRobotLink({BleRobotInfo? robotInfo, List<WifiNetwork>? nets})
      : robotInfo = robotInfo ?? const BleRobotInfo(id: 'robot-01', fw: 't5-api-5', ssid: 'Cu', host: '1.2.3.4', port: 8000),
        nets = nets ?? const [WifiNetwork('A', -40, false), WifiNetwork('B', -60, true)];

  BleRobotInfo robotInfo;
  List<WifiNetwork> nets;
  final sent = <String>[];
  final commands = <String>[];
  bool failWrite = false;
  bool failInfo = false;
  int networkReads = 0;
  bool closed = false;
  final _status = StreamController<String>.broadcast();
  final _done = Completer<void>();

  void emit(String s) => _status.add(s);

  void drop() {
    if (!_done.isCompleted) _done.complete();
  }

  @override
  Future<BleRobotInfo> info() async {
    if (failInfo) throw Exception('info');
    return robotInfo;
  }

  @override
  Future<List<WifiNetwork>> networks() async {
    networkReads++;
    return nets;
  }

  @override
  Future<void> rescan() async => commands.add('scan');

  @override
  Future<void> sendConfig(String json) async {
    if (failWrite) throw Exception('pairing refused');
    sent.add(json);
  }

  @override
  Stream<String> get status => _status.stream;

  @override
  Future<void> get done => _done.future;

  @override
  Future<void> disconnect() async => closed = true;
}

class FakeRobotBle implements RobotBle {
  FakeRobotBle({this.bleState = BleState.ready, List<FoundRobot>? found, FakeRobotLink? link, this.scanError = false})
      : found = found ?? const [FoundRobot('r1', 'Robot-01', -55)],
        link = link ?? FakeRobotLink();

  final BleState bleState;
  final List<FoundRobot> found;
  final FakeRobotLink link;
  final bool scanError;
  int scans = 0;
  int connects = 0;

  @override
  Future<BleState> state() async => bleState;

  @override
  Stream<List<FoundRobot>> scan(Duration timeout) {
    scans++;
    if (scanError) return Stream.error(Exception('scan'));
    return Stream.value(found);
  }

  @override
  Future<void> stopScan() async {}

  @override
  Future<RobotLink> connect(FoundRobot robot) async {
    connects++;
    return link;
  }
}

class FakeOfflineEngine implements OfflineEngine {
  OfflineStatus statusValue = const OfflineStatus(
      speechVi: 'installed', speechEn: 'installed', translation: 'installed', voiceVi: true, voiceEn: true);
  Transcript transcript = const Transcript('Xin chào', 'vi');
  String translation = 'Hello';
  String? lookupResult;
  Int16List speech = Int16List(1024);
  int count = 0;
  String path = '';
  Completer<void>? transcribeGate;
  Object? translateError;
  final calls = <String>[];
  final awake = <bool>[];
  final installs = <String>[];
  List<String> lastLangs = const [];

  @override
  Future<OfflineStatus> status() async => statusValue;

  @override
  Future<void> install(String what) async => installs.add(what);

  @override
  Future<Transcript> transcribe(Int16List pcm, List<String> langs) async {
    calls.add('transcribe');
    lastLangs = langs;
    await transcribeGate?.future;
    return transcript;
  }

  @override
  Future<String> translate(String text, String from, String to) async {
    calls.add('translate:$from>$to');
    final e = translateError;
    if (e != null) throw e;
    return translation;
  }

  @override
  Future<Int16List> speak(String text, String lang) async {
    calls.add('speak:$lang');
    return speech;
  }

  @override
  Future<String?> lookup(String norm, String src) async {
    calls.add('lookup:$norm');
    return lookupResult;
  }

  @override
  Future<String> phrasebookPath() async => path;

  @override
  Future<int> phrasebookCount() async => count;

  @override
  Future<void> keepAwake(bool on) async => awake.add(on);

  @override
  Future<void> recordStart() async => calls.add('recordStart');

  @override
  Future<Int16List> recordStop() async {
    calls.add('recordStop');
    return Int16List(16000);
  }

  @override
  Future<void> play(Int16List pcm) async => calls.add('play');
}
