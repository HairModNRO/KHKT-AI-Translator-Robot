import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/connection.dart';
import '../api/models.dart';
import '../audio/history_player.dart';
import '../ble/robot_ble.dart';
import '../live/live_events.dart';
import '../offline/offline_engine.dart';
import '../offline/offline_host.dart';
import '../offline/phrasebook_downloader.dart';
import '../push/push_settings.dart';
import 'control_screen.dart';
import 'history_screen.dart';
import 'live_screen.dart';
import 'offline_check_screen.dart';
import 'offline_mode_screen.dart';
import 'wifi_setup_screen.dart';

class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key, required this.connection, required this.onDisconnect, this.push, this.ble, this.offlineEngine});

  final Connection connection;
  final VoidCallback onDisconnect;
  final PushSettings? push;
  final RobotBle? ble;
  final OfflineEngine? offlineEngine;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  static const _titles = ['Trực tiếp', 'Lịch sử', 'Điều khiển'];

  late final ApiClient _api = ApiClient(widget.connection);
  late final LiveEvents _live = LiveEvents(widget.connection)..start();
  late final HistoryPlayer _player = HistoryPlayer(_api);
  OfflineHost? _offline;
  final _viEnOnly = ValueNotifier<bool>(true);
  int _tab = 0;

  @override
  void initState() {
    super.initState();
    widget.push?.apply(defaultRobotId);
    final engine = widget.offlineEngine;
    if (engine != null) _offline = OfflineHost(engine, onUtterance: _live.addLocal)..start();
  }

  void _openWifiSetup() {
    final uri = Uri.parse(widget.connection.baseUrl);
    Navigator.of(context).push(MaterialPageRoute<void>(
      builder: (_) => WifiSetupScreen(ble: widget.ble!, host: uri.host, port: uri.port),
    ));
  }

  void _openOfflineCheck() {
    final engine = widget.offlineEngine!;
    Navigator.of(context).push(MaterialPageRoute<void>(
      builder: (_) => OfflineCheckScreen(engine: engine, downloader: PhrasebookDownloader(widget.connection, engine)),
    ));
  }

  void _openOfflineMode() {
    Navigator.of(context).push(MaterialPageRoute<void>(
      builder: (_) => OfflineModeScreen(
        engine: widget.offlineEngine!,
        host: _offline,
        ble: widget.ble,
        downloader: PhrasebookDownloader(widget.connection, widget.offlineEngine!),
      ),
    ));
  }

  @override
  void dispose() {
    _offline?.dispose();
    _live.dispose();
    _player.dispose();
    _api.close();
    _viEnOnly.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: Text(_titles[_tab]),
        actions: [
          IconButton(icon: const Icon(Icons.logout), tooltip: 'Đổi máy chủ', onPressed: widget.onDisconnect),
        ],
      ),
      body: IndexedStack(
        index: _tab,
        children: [
          LiveScreen(live: _live, offline: _offline, viEnOnly: _viEnOnly),
          HistoryScreen(api: _api, play: _player.play),
          ControlScreen(
            api: _api,
            onSettings: (s) => _viEnOnly.value = s.viEnOnly,
            push: widget.push,
            onWifiSetup: widget.ble == null ? null : _openWifiSetup,
            onOfflineMode: widget.offlineEngine == null ? null : _openOfflineMode,
            onOfflineCheck: widget.offlineEngine == null ? null : _openOfflineCheck,
          ),
        ],
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tab,
        onDestinationSelected: (i) => setState(() => _tab = i),
        destinations: const [
          NavigationDestination(icon: Icon(Icons.forum_outlined), label: 'Trực tiếp'),
          NavigationDestination(icon: Icon(Icons.history), label: 'Lịch sử'),
          NavigationDestination(icon: Icon(Icons.tune), label: 'Điều khiển'),
        ],
      ),
    );
  }
}
