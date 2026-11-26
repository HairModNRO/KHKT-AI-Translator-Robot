import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/connection.dart';
import '../api/models.dart';
import '../ble/robot_ble.dart';
import '../offline/offline_engine.dart';
import '../storage/connection_store.dart';
import 'offline_mode_screen.dart';
import 'wifi_setup_screen.dart';

typedef ConnectionCheck = Future<RobotInfo> Function(Connection connection);

Future<RobotInfo> checkConnection(Connection connection) async {
  final api = ApiClient(connection);
  try {
    return await api.getRobot(defaultRobotId);
  } finally {
    api.close();
  }
}

class ConnectScreen extends StatefulWidget {
  const ConnectScreen({
    super.key,
    required this.store,
    required this.onConnected,
    this.check = checkConnection,
    this.ble,
    this.offlineEngine,
  });

  final ConnectionStore store;
  final ValueChanged<Connection> onConnected;
  final ConnectionCheck check;
  final RobotBle? ble;
  final OfflineEngine? offlineEngine;

  @override
  State<ConnectScreen> createState() => _ConnectScreenState();
}

class _ConnectScreenState extends State<ConnectScreen> {
  final _url = TextEditingController(text: 'http://15.235.204.230:14445');
  final _key = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _url.dispose();
    _key.dispose();
    super.dispose();
  }

  Future<void> _connect() async {
    final connection = Connection(Connection.normalize(_url.text), _key.text.trim());
    if (connection.key.isEmpty) {
      setState(() => _error = 'Nhập khoá ứng dụng');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.check(connection);
      await widget.store.save(connection);
      widget.onConnected(connection);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Kết nối robot')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          TextField(
            key: const Key('url'),
            controller: _url,
            keyboardType: TextInputType.url,
            autocorrect: false,
            decoration: const InputDecoration(labelText: 'Địa chỉ máy chủ', border: OutlineInputBorder()),
          ),
          const SizedBox(height: 12),
          TextField(
            key: const Key('key'),
            controller: _key,
            obscureText: true,
            autocorrect: false,
            enableSuggestions: false,
            decoration: const InputDecoration(labelText: 'Khoá ứng dụng', border: OutlineInputBorder()),
          ),
          const SizedBox(height: 12),
          if (_error != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 12),
              child: Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
            ),
          FilledButton(
            key: const Key('connect'),
            onPressed: _busy ? null : _connect,
            child: Text(_busy ? 'Đang kiểm tra…' : 'Kết nối'),
          ),
          if (widget.ble != null) ...[
            const SizedBox(height: 12),
            OutlinedButton.icon(
              key: const Key('wifi-setup'),
              icon: const Icon(Icons.bluetooth),
              label: const Text('Cài WiFi qua Bluetooth'),
              onPressed: () => Navigator.of(context).push(
                MaterialPageRoute<void>(builder: (_) => WifiSetupScreen(ble: widget.ble!)),
              ),
            ),
          ],
          if (widget.offlineEngine != null) ...[
            const SizedBox(height: 12),
            OutlinedButton.icon(
              key: const Key('offline-mode'),
              icon: const Icon(Icons.wifi_off),
              label: const Text('Chế độ offline (không cần máy chủ)'),
              onPressed: () => Navigator.of(context).push(
                MaterialPageRoute<void>(builder: (_) => OfflineModeScreen(engine: widget.offlineEngine!, ble: widget.ble)),
              ),
            ),
          ],
        ],
      ),
    );
  }
}
