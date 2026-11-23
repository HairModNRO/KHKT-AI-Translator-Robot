import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';

import '../ble/robot_ble.dart';

String setupStatusText(String status) => switch (status) {
      'waiting' => '',
      'scanning' => 'Robot đang quét WiFi…',
      'testing' => 'Robot đang thử kết nối…',
      'ok' => 'Xong! Robot đang khởi động lại',
      'fail:no_ssid' => 'Robot không thấy mạng này',
      'fail:auth' => 'Sai mật khẩu WiFi',
      'fail:timeout' => 'Hết thời gian chờ WiFi, thử lại',
      'fail:bad_value' => 'Thông tin chưa hợp lệ',
      'fail:bad_json' => 'Lỗi dữ liệu, thử lại',
      _ => status,
    };

enum _Step { checking, unavailable, searching, connecting, form, done }

class WifiSetupScreen extends StatefulWidget {
  const WifiSetupScreen({
    super.key,
    required this.ble,
    this.host,
    this.port,
    this.scanTimeout = const Duration(seconds: 15),
  });

  final RobotBle ble;
  final String? host;
  final int? port;
  final Duration scanTimeout;

  @override
  State<WifiSetupScreen> createState() => _WifiSetupScreenState();
}

class _WifiSetupScreenState extends State<WifiSetupScreen> {
  final _ssid = TextEditingController();
  final _pass = TextEditingController();
  final _host = TextEditingController();
  final _port = TextEditingController();
  _Step _step = _Step.checking;
  String _message = '';
  List<FoundRobot> _found = [];
  List<WifiNetwork> _networks = [];
  RobotLink? _link;
  bool _sending = false;
  bool _rescanning = false;
  StreamSubscription<List<FoundRobot>>? _scanSub;
  StreamSubscription<String>? _statusSub;
  Timer? _scanTimer;

  @override
  void initState() {
    super.initState();
    _start();
  }

  @override
  void dispose() {
    _scanTimer?.cancel();
    _scanSub?.cancel();
    _statusSub?.cancel();
    _link?.disconnect();
    _ssid.dispose();
    _pass.dispose();
    _host.dispose();
    _port.dispose();
    super.dispose();
  }

  Future<void> _start() async {
    final s = await widget.ble.state();
    if (!mounted) return;
    if (s != BleState.ready) {
      setState(() {
        _step = _Step.unavailable;
        _message = switch (s) {
          BleState.off => 'Bật Bluetooth trên iPhone rồi thử lại',
          BleState.unauthorized => 'Cho phép app dùng Bluetooth trong Cài đặt rồi thử lại',
          _ => 'Máy này không có Bluetooth',
        };
      });
      return;
    }
    _search();
  }

  void _search() {
    setState(() {
      _step = _Step.searching;
      _found = [];
      _message = '';
    });
    _scanSub?.cancel();
    _scanSub = widget.ble.scan(widget.scanTimeout).listen(
      (r) {
        if (mounted) setState(() => _found = r);
      },
      onError: (Object _) {
        if (mounted) setState(() => _message = 'Không quét được Bluetooth, thử lại');
      },
    );
    _scanTimer?.cancel();
    _scanTimer = Timer(widget.scanTimeout, () async {
      unawaited(_scanSub?.cancel());
      await widget.ble.stopScan();
      if (mounted && _step == _Step.searching && _found.isEmpty) {
        setState(() => _message = 'Không tìm thấy robot. Giữ nút nói trong lúc cắm điện khoảng 3 giây rồi thử lại');
      }
    });
  }

  Future<void> _connect(FoundRobot robot) async {
    if (_step != _Step.searching) return;
    setState(() {
      _step = _Step.connecting;
      _message = '';
    });
    _scanTimer?.cancel();
    unawaited(_scanSub?.cancel());
    await widget.ble.stopScan();
    RobotLink? link;
    try {
      link = await widget.ble.connect(robot);
      final info = await link.info();
      final nets = await link.networks();
      if (!mounted) {
        await link.disconnect();
        return;
      }
      _link = link;
      _statusSub?.cancel();
      _statusSub = link.status.listen(_onStatus);
      unawaited(link.done.then((_) => _onDropped()));
      _ssid.text = info.ssid;
      _host.text = widget.host ?? info.host;
      _port.text = '${widget.port ?? info.port}';
      setState(() {
        _networks = nets;
        _step = _Step.form;
      });
    } on Exception {
      await link?.disconnect();
      if (!mounted) return;
      _search();
      setState(() => _message = 'Không kết nối được robot, thử lại');
    }
  }

  Future<void> _onStatus(String s) async {
    if (!mounted) return;
    if (s == 'waiting' && _rescanning) {
      _rescanning = false;
      final nets = await _link!.networks();
      if (!mounted) return;
      setState(() {
        _networks = nets;
        _message = '';
      });
      return;
    }
    setState(() {
      _message = setupStatusText(s);
      if (s == 'ok') _step = _Step.done;
      if (s.startsWith('fail:')) _sending = false;
    });
  }

  void _onDropped() {
    if (!mounted || _step == _Step.done) return;
    _rescanning = false;
    if (_sending) {
      setState(() {
        _step = _Step.done;
        _message = 'Robot đã ngắt Bluetooth — nếu robot vào được WiFi, đèn xanh sẽ sáng';
      });
      return;
    }
    _link = null;
    _search();
    setState(() => _message = 'Mất kết nối Bluetooth với robot');
  }

  Future<void> _rescan() async {
    _rescanning = true;
    try {
      await _link!.rescan();
    } on Exception {
      _rescanning = false;
      if (mounted) setState(() => _message = 'Không làm mới được danh sách');
    }
  }

  Future<void> _send() async {
    final ssid = _ssid.text.trim();
    final pass = _pass.text;
    final host = _host.text.trim();
    final port = int.tryParse(_port.text.trim());
    final ssidBytes = utf8.encode(ssid).length;
    final passBytes = utf8.encode(pass).length;
    final hostBytes = utf8.encode(host).length;
    final valid = ssidBytes >= 1 &&
        ssidBytes <= 32 &&
        (passBytes == 0 || (passBytes >= 8 && passBytes <= 63)) &&
        hostBytes >= 1 &&
        hostBytes <= 63 &&
        port != null &&
        port >= 1 &&
        port <= 65535;
    if (!valid) {
      setState(() => _message = 'Thông tin chưa hợp lệ');
      return;
    }
    setState(() {
      _sending = true;
      _message = 'Đang gửi…';
    });
    try {
      await _link!.sendConfig(configJson(ssid: ssid, pass: pass, host: host, port: port));
    } on Exception {
      if (!mounted) return;
      setState(() {
        _sending = false;
        _message = 'Cần bấm Ghép đôi để gửi mật khẩu';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Cài WiFi cho robot')),
      body: switch (_step) {
        _Step.checking || _Step.connecting => const Center(child: CircularProgressIndicator()),
        _Step.unavailable => _center([
            Text(_message, textAlign: TextAlign.center),
            const SizedBox(height: 16),
            FilledButton(key: const Key('retry'), onPressed: _start, child: const Text('Thử lại')),
          ]),
        _Step.searching => _searching(),
        _Step.form => _form(),
        _Step.done => _center([
            const Icon(Icons.check_circle_outline, size: 64),
            const SizedBox(height: 16),
            Text(_message, key: const Key('message'), textAlign: TextAlign.center),
            const SizedBox(height: 16),
            FilledButton(key: const Key('finish'), onPressed: () => Navigator.of(context).maybePop(), child: const Text('Xong')),
          ]),
      },
    );
  }

  Widget _center(List<Widget> children) => Center(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Column(mainAxisSize: MainAxisSize.min, children: children),
        ),
      );

  Widget _searching() => ListView(
        padding: const EdgeInsets.all(16),
        children: [
          const Text('Giữ nút nói trong lúc cắm điện khoảng 3 giây, hai đèn nháy luân phiên là robot đang chờ cài.'),
          const SizedBox(height: 16),
          if (_found.isEmpty && _message.isEmpty) const LinearProgressIndicator(),
          for (final r in _found)
            ListTile(
              key: Key('robot-${r.id}'),
              leading: const Icon(Icons.smart_toy_outlined),
              title: Text(r.name.isEmpty ? r.id : r.name),
              subtitle: Text('${r.rssi} dBm'),
              onTap: () => _connect(r),
            ),
          if (_message.isNotEmpty) ...[
            const SizedBox(height: 16),
            Text(_message, key: const Key('message')),
          ],
          const SizedBox(height: 16),
          OutlinedButton(key: const Key('search-again'), onPressed: _search, child: const Text('Tìm lại')),
        ],
      );

  Widget _form() => ListView(
        padding: const EdgeInsets.all(16),
        children: [
          const Text('Hotspot iPhone cần bật "Tối đa hoá tương thích" (2,4 GHz) thì robot mới vào được.'),
          const SizedBox(height: 8),
          for (final n in _networks)
            ListTile(
              dense: true,
              leading: Icon(n.open ? Icons.wifi : Icons.wifi_lock),
              title: Text(n.ssid),
              subtitle: Text('${n.rssi} dBm'),
              onTap: () => setState(() => _ssid.text = n.ssid),
            ),
          TextButton(key: const Key('rescan'), onPressed: _rescan, child: const Text('Làm mới danh sách')),
          TextField(key: const Key('ssid'), controller: _ssid, decoration: const InputDecoration(labelText: 'Tên WiFi')),
          TextField(
            key: const Key('pass'),
            controller: _pass,
            obscureText: true,
            enableSuggestions: false,
            autocorrect: false,
            decoration: const InputDecoration(labelText: 'Mật khẩu WiFi (để trống nếu mạng không mật khẩu)'),
          ),
          TextField(key: const Key('host'), controller: _host, decoration: const InputDecoration(labelText: 'Địa chỉ máy chủ')),
          TextField(
            key: const Key('port'),
            controller: _port,
            keyboardType: TextInputType.number,
            decoration: const InputDecoration(labelText: 'Cổng'),
          ),
          const SizedBox(height: 16),
          FilledButton(key: const Key('send'), onPressed: _sending ? null : _send, child: const Text('Gửi cho robot')),
          const SizedBox(height: 12),
          Text(_message, key: const Key('message')),
        ],
      );
}
