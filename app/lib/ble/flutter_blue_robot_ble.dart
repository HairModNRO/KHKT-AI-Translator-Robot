import 'dart:async';
import 'dart:convert';

import 'package:flutter_blue_plus/flutter_blue_plus.dart';

import 'robot_ble.dart';

class FlutterBlueRobotBle implements RobotBle {
  final _devices = <String, BluetoothDevice>{};

  @override
  Future<BleState> state() async {
    if (!await FlutterBluePlus.isSupported) return BleState.unsupported;
    final s = await FlutterBluePlus.adapterState
        .where((s) => s != BluetoothAdapterState.unknown)
        .first
        .timeout(const Duration(seconds: 30), onTimeout: () => BluetoothAdapterState.unknown);
    return switch (s) {
      BluetoothAdapterState.on => BleState.ready,
      BluetoothAdapterState.unauthorized => BleState.unauthorized,
      _ => BleState.off,
    };
  }

  @override
  Stream<List<FoundRobot>> scan(Duration timeout) async* {
    await FlutterBluePlus.startScan(withServices: [Guid(robotServiceUuid)], timeout: timeout);
    yield* FlutterBluePlus.onScanResults.map((results) {
      for (final r in results) {
        _devices[r.device.remoteId.str] = r.device;
      }
      return results
          .map((r) => FoundRobot(
                r.device.remoteId.str,
                r.advertisementData.advName.isNotEmpty ? r.advertisementData.advName : r.device.platformName,
                r.rssi,
              ))
          .toList();
    });
  }

  @override
  Future<void> stopScan() => FlutterBluePlus.stopScan();

  @override
  Future<RobotLink> connect(FoundRobot robot) async {
    final d = _devices[robot.id] ?? BluetoothDevice.fromId(robot.id);
    await d.connect(license: License.nonprofit, timeout: const Duration(seconds: 15));
    try {
      final services = await d.discoverServices();
      final s = services.firstWhere((s) => s.uuid == Guid(robotServiceUuid));
      BluetoothCharacteristic c(String uuid) => s.characteristics.firstWhere((c) => c.uuid == Guid(uuid));
      final link = _FbpLink(d, c(infoUuid), c(networksUuid), c(configUuid), c(statusUuid), c(commandUuid));
      await link.init();
      return link;
    } catch (e) {
      await d.disconnect();
      if (e is Exception) rethrow;
      throw Exception('robot_service_missing');
    }
  }
}

class _FbpLink implements RobotLink {
  _FbpLink(this._device, this._info, this._networks, this._config, this._status, this._command);

  final BluetoothDevice _device;
  final BluetoothCharacteristic _info;
  final BluetoothCharacteristic _networks;
  final BluetoothCharacteristic _config;
  final BluetoothCharacteristic _status;
  final BluetoothCharacteristic _command;
  final _statusCtrl = StreamController<String>.broadcast();
  final _done = Completer<void>();
  StreamSubscription<List<int>>? _valueSub;
  StreamSubscription<BluetoothConnectionState>? _connSub;

  Future<void> init() async {
    _valueSub = _status.onValueReceived.listen((v) => _statusCtrl.add(_text(v)));
    try {
      await _status.setNotifyValue(true);
    } catch (_) {
      await _valueSub?.cancel();
      rethrow;
    }
    _connSub = _device.connectionState.listen((s) {
      if (s == BluetoothConnectionState.disconnected && !_done.isCompleted) _done.complete();
    });
  }

  String _text(List<int> v) => utf8.decode(v, allowMalformed: true);

  @override
  Future<BleRobotInfo> info() async =>
      BleRobotInfo.fromJson(jsonDecode(_text(await _info.read())) as Map<String, dynamic>);

  @override
  Future<List<WifiNetwork>> networks() async => parseNetworks(_text(await _networks.read()));

  @override
  Future<void> rescan() => _command.write(utf8.encode('scan'));

  @override
  Future<void> sendConfig(String json) => _config.write(utf8.encode(json), allowLongWrite: true);

  @override
  Stream<String> get status => _statusCtrl.stream;

  @override
  Future<void> get done => _done.future;

  @override
  Future<void> disconnect() async {
    await _valueSub?.cancel();
    await _connSub?.cancel();
    await _device.disconnect();
    await _statusCtrl.close();
  }
}
