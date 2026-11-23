import 'dart:convert';

const robotServiceUuid = '6f2a0001-8b5e-4c1e-9a43-2b7f4d1c0a00';
const infoUuid = '6f2a0002-8b5e-4c1e-9a43-2b7f4d1c0a00';
const networksUuid = '6f2a0003-8b5e-4c1e-9a43-2b7f4d1c0a00';
const configUuid = '6f2a0004-8b5e-4c1e-9a43-2b7f4d1c0a00';
const statusUuid = '6f2a0005-8b5e-4c1e-9a43-2b7f4d1c0a00';
const commandUuid = '6f2a0006-8b5e-4c1e-9a43-2b7f4d1c0a00';

enum BleState { ready, off, unauthorized, unsupported }

class FoundRobot {
  const FoundRobot(this.id, this.name, this.rssi);

  final String id;
  final String name;
  final int rssi;
}

class BleRobotInfo {
  const BleRobotInfo({required this.id, required this.fw, required this.ssid, required this.host, required this.port});

  factory BleRobotInfo.fromJson(Map<String, dynamic> j) => BleRobotInfo(
        id: j['id'] as String? ?? '',
        fw: j['fw'] as String? ?? '',
        ssid: j['ssid'] as String? ?? '',
        host: j['host'] as String? ?? '',
        port: (j['port'] as num?)?.toInt() ?? 0,
      );

  final String id;
  final String fw;
  final String ssid;
  final String host;
  final int port;
}

class WifiNetwork {
  const WifiNetwork(this.ssid, this.rssi, this.open);

  factory WifiNetwork.fromJson(Map<String, dynamic> j) =>
      WifiNetwork(j['ssid'] as String? ?? '', (j['rssi'] as num?)?.toInt() ?? 0, j['open'] as bool? ?? false);

  final String ssid;
  final int rssi;
  final bool open;
}

List<WifiNetwork> parseNetworks(String json) =>
    (jsonDecode(json) as List).map((e) => WifiNetwork.fromJson(e as Map<String, dynamic>)).toList();

String configJson({required String ssid, required String pass, required String host, required int port}) =>
    jsonEncode({'ssid': ssid, 'pass': pass, 'host': host, 'port': port});

abstract class RobotLink {
  Future<BleRobotInfo> info();
  Future<List<WifiNetwork>> networks();
  Future<void> rescan();
  Future<void> sendConfig(String json);
  Stream<String> get status;
  Future<void> get done;
  Future<void> disconnect();
}

abstract class RobotBle {
  Future<BleState> state();
  Stream<List<FoundRobot>> scan(Duration timeout);
  Future<void> stopScan();
  Future<RobotLink> connect(FoundRobot robot);
}
