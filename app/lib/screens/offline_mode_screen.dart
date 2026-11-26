import 'package:flutter/material.dart';

import '../ble/robot_ble.dart';
import '../offline/offline_engine.dart';
import '../offline/offline_host.dart';
import '../offline/phrasebook_downloader.dart';
import '../widgets/utterance_tile.dart';
import 'offline_check_screen.dart';
import 'wifi_setup_screen.dart';

class OfflineModeScreen extends StatefulWidget {
  const OfflineModeScreen({super.key, required this.engine, this.host, this.ble, this.downloader});

  final OfflineEngine engine;
  final OfflineHost? host;
  final RobotBle? ble;
  final PhrasebookDownloader? downloader;

  @override
  State<OfflineModeScreen> createState() => _OfflineModeScreenState();
}

class _OfflineModeScreenState extends State<OfflineModeScreen> {
  late final OfflineHost _host = widget.host ?? (OfflineHost(widget.engine, onUtterance: (_) {})..start());

  @override
  void dispose() {
    if (widget.host == null) _host.dispose();
    super.dispose();
  }

  void _open(Widget screen) => Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => screen));

  Widget _step(int n, String title, String subtitle, {Key? key, VoidCallback? onTap}) => ListTile(
        key: key,
        contentPadding: EdgeInsets.zero,
        leading: CircleAvatar(radius: 14, child: Text('$n')),
        title: Text(title),
        subtitle: Text(subtitle),
        trailing: onTap == null ? null : const Icon(Icons.chevron_right),
        onTap: onTap,
      );

  @override
  Widget build(BuildContext context) {
    final ble = widget.ble;
    return Scaffold(
      appBar: AppBar(title: const Text('Chế độ offline')),
      body: ListenableBuilder(
        listenable: _host,
        builder: (context, _) {
          final scheme = Theme.of(context).colorScheme;
          final connected = _host.robotConnected;
          return ListView(
            padding: const EdgeInsets.all(16),
            children: [
              Container(
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color: connected ? scheme.primaryContainer : scheme.surfaceContainerHighest,
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Column(
                  children: [
                    Row(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        if (connected)
                          const Icon(Icons.check_circle, color: Colors.green)
                        else
                          const SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2)),
                        const SizedBox(width: 8),
                        Text(connected ? 'Robot đã nối iPhone' : 'Đang chờ robot nối iPhone…',
                            key: const Key('offline-status'), style: Theme.of(context).textTheme.titleMedium),
                      ],
                    ),
                    const SizedBox(height: 4),
                    const Text('Chỉ dịch Việt – Anh'),
                  ],
                ),
              ),
              if (_host.error != null)
                Padding(
                  padding: const EdgeInsets.only(top: 8),
                  child: Text('Không mở được máy chủ offline: ${_host.error}', style: TextStyle(color: scheme.error)),
                ),
              if (_host.lastError == 'offline-missing')
                Padding(
                  padding: const EdgeInsets.only(top: 8),
                  child: Text('Thiếu gói nghe/dịch – bấm Kiểm tra gói offline', style: TextStyle(color: scheme.error)),
                ),
              const SizedBox(height: 8),
              _step(1, 'Bật Điểm truy cập cá nhân',
                  'Cài đặt › Điểm truy cập cá nhân: bật Cho phép người khác kết nối và Tối đa hoá tương thích'),
              _step(2, 'Cho robot vào WiFi hotspot iPhone',
                  'Giữ nút nói lúc cắm điện 3 giây, rồi chọn tên hotspot iPhone (chỉ cần làm 1 lần)',
                  key: const Key('offline-wifi'), onTap: ble == null ? null : () => _open(WifiSetupScreen(ble: ble))),
              _step(3, 'Giữ app mở ở màn này', 'Robot tự nối sau khoảng 10 giây, đèn xanh nháy chậm'),
              ListTile(
                key: const Key('offline-check'),
                contentPadding: EdgeInsets.zero,
                leading: const Icon(Icons.fact_check_outlined),
                title: const Text('Kiểm tra gói offline'),
                trailing: const Icon(Icons.chevron_right),
                onTap: () => _open(OfflineCheckScreen(engine: widget.engine, downloader: widget.downloader)),
              ),
              const Divider(),
              Text('Câu vừa dịch', style: Theme.of(context).textTheme.titleSmall),
              if (_host.recent.isEmpty)
                const Padding(padding: EdgeInsets.symmetric(vertical: 12), child: Text('Chưa có câu nào.'))
              else
                for (final u in _host.recent) UtteranceTile(item: u),
            ],
          );
        },
      ),
    );
  }
}
