import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';

import '../live/live_events.dart';
import '../offline/offline_host.dart';
import '../widgets/utterance_tile.dart';

String statusText(LiveEvents live) {
  if (!live.connected) return 'Đang kết nối máy chủ…';
  final s = live.status;
  if (s == null || !s.online) return 'Robot ngoại tuyến';
  return switch (s.state) {
    'listening' => 'Robot đang nghe',
    'translating' => 'Robot đang dịch',
    'speaking' => 'Robot đang nói',
    _ => 'Robot sẵn sàng',
  };
}

class LiveScreen extends StatelessWidget {
  const LiveScreen({super.key, required this.live, this.offline, this.viEnOnly});

  final LiveEvents live;
  final OfflineHost? offline;
  final ValueListenable<bool>? viEnOnly;

  @override
  Widget build(BuildContext context) {
    final host = offline;
    final mode = viEnOnly;
    return ListenableBuilder(
      listenable: Listenable.merge([live, ?host, ?mode]),
      builder: (context, _) {
        final scheme = Theme.of(context).colorScheme;
        final viaPhone = host?.robotConnected ?? false;
        final online = viaPhone || (live.connected && (live.status?.online ?? false));
        return Column(
          children: [
            Container(
              width: double.infinity,
              padding: const EdgeInsets.all(12),
              color: online ? scheme.primaryContainer : scheme.errorContainer,
              child: Column(
                children: [
                  Text(viaPhone ? 'Offline: robot đang dịch bằng iPhone' : statusText(live),
                      key: const Key('status'), textAlign: TextAlign.center),
                  if (viaPhone && !(mode?.value ?? true))
                    const Text('Offline chỉ dịch Việt – Anh', key: Key('offline-vi-en'), textAlign: TextAlign.center),
                ],
              ),
            ),
            if (host?.error != null)
              Padding(
                padding: const EdgeInsets.all(8),
                child: Text('Không mở được máy chủ offline: ${host!.error}', style: TextStyle(color: scheme.error)),
              ),
            if (host?.lastError == 'offline-missing')
              Padding(
                padding: const EdgeInsets.all(8),
                child: Text('Thiếu gói nghe/dịch – vào Điều khiển › Kiểm tra offline', style: TextStyle(color: scheme.error)),
              ),
            Expanded(
              child: live.items.isEmpty
                  ? const Center(child: Text('Chưa có câu nào, hãy nói với robot.'))
                  : ListView.builder(
                      itemCount: live.items.length,
                      itemBuilder: (context, i) => UtteranceTile(item: live.items[i]),
                    ),
            ),
          ],
        );
      },
    );
  }
}
