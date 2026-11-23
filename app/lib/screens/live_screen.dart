import 'package:flutter/material.dart';

import '../live/live_events.dart';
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
  const LiveScreen({super.key, required this.live});

  final LiveEvents live;

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: live,
      builder: (context, _) {
        final scheme = Theme.of(context).colorScheme;
        final online = live.connected && (live.status?.online ?? false);
        return Column(
          children: [
            Container(
              width: double.infinity,
              padding: const EdgeInsets.all(12),
              color: online ? scheme.primaryContainer : scheme.errorContainer,
              child: Text(statusText(live), key: const Key('status'), textAlign: TextAlign.center),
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
