import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:translator/ble/robot_ble.dart';

void main() {
  test('parses robot info', () {
    final i = BleRobotInfo.fromJson(
        jsonDecode('{"id":"robot-01","fw":"t5-api-5","ssid":"Nha","host":"1.2.3.4","port":14445}') as Map<String, dynamic>);
    expect([i.id, i.fw, i.ssid, i.host, i.port], ['robot-01', 't5-api-5', 'Nha', '1.2.3.4', 14445]);
  });

  test('parses networks in order', () {
    final n = parseNetworks('[{"ssid":"A","rssi":-40,"open":false},{"ssid":"B","rssi":-50,"open":true}]');
    expect(n.map((e) => e.ssid), ['A', 'B']);
    expect(n[1].open, isTrue);
    expect(n[0].rssi, -40);
  });

  test('builds the config json', () {
    final j = jsonDecode(configJson(ssid: 'Nhà Lan', pass: '12345678', host: '15.235.204.230', port: 14445));
    expect(j, {'ssid': 'Nhà Lan', 'pass': '12345678', 'host': '15.235.204.230', 'port': 14445});
  });
}
