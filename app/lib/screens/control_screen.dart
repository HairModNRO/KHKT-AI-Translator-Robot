import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/models.dart';
import '../push/push_settings.dart';

class ControlScreen extends StatefulWidget {
  const ControlScreen({super.key, required this.api, this.push, this.onWifiSetup});

  final ApiClient api;
  final PushSettings? push;
  final VoidCallback? onWifiSetup;

  @override
  State<ControlScreen> createState() => _ControlScreenState();
}

class _ControlScreenState extends State<ControlScreen> {
  final _text = TextEditingController();
  double _volume = 100;
  String _direction = 'auto';
  String _lang = 'en';
  bool _sending = false;

  @override
  void initState() {
    super.initState();
    _loadRobot();
  }

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  Future<void> _loadRobot() async {
    try {
      final info = await widget.api.getRobot(defaultRobotId);
      if (!mounted) return;
      setState(() {
        _volume = info.volume.toDouble();
        _direction = info.direction;
      });
    } on ApiException catch (e) {
      _show(e.message);
    }
  }

  Future<void> _apply({int? volume, String? direction}) async {
    try {
      final s = await widget.api.putSettings(defaultRobotId, volume: volume, direction: direction);
      if (!mounted) return;
      setState(() {
        _volume = s.volume.toDouble();
        _direction = s.direction;
      });
    } on ApiException catch (e) {
      _show(e.message);
    }
  }

  Future<void> _setPush(bool value) async {
    var ok = false;
    try {
      ok = await widget.push!.setPerSentence(value, defaultRobotId);
    } on Exception {
      ok = false;
    }
    if (!ok) _show('Không đổi được thông báo');
  }

  Future<void> _say() async {
    final text = _text.text.trim();
    if (text.isEmpty) {
      _show('Nhập câu cho robot nói');
      return;
    }
    setState(() => _sending = true);
    try {
      await widget.api.say(defaultRobotId, text, _lang);
      _show('Đã gửi cho robot');
    } on ApiException catch (e) {
      _show(e.message);
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }

  void _show(String message) {
    if (!mounted) return;
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(message)));
  }

  @override
  Widget build(BuildContext context) {
    final title = Theme.of(context).textTheme.titleMedium;
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text('Âm lượng: ${_volume.round()}%', style: title),
        Slider(
          key: const Key('volume'),
          value: _volume,
          min: 0,
          max: 100,
          divisions: 20,
          label: '${_volume.round()}',
          onChanged: (v) => setState(() => _volume = v),
          onChangeEnd: (v) => _apply(volume: v.round()),
        ),
        const SizedBox(height: 16),
        Text('Hướng dịch', style: title),
        const SizedBox(height: 8),
        SegmentedButton<String>(
          segments: const [
            ButtonSegment(value: 'auto', label: Text('Tự động')),
            ButtonSegment(value: 'vi-en', label: Text('Việt → Anh')),
            ButtonSegment(value: 'en-vi', label: Text('Anh → Việt')),
          ],
          selected: {_direction},
          onSelectionChanged: (s) => _apply(direction: s.first),
        ),
        if (widget.push != null) ...[
          const SizedBox(height: 16),
          ListenableBuilder(
            listenable: widget.push!,
            builder: (context, _) => SwitchListTile(
              key: const Key('push-per-sentence'),
              contentPadding: EdgeInsets.zero,
              title: const Text('Thông báo từng câu'),
              subtitle: const Text('Báo robot mất kết nối luôn bật'),
              value: widget.push!.perSentence,
              onChanged: _setPush,
            ),
          ),
        ],
        const SizedBox(height: 24),
        Text('Cho robot nói', style: title),
        const SizedBox(height: 8),
        TextField(
          key: const Key('say-text'),
          controller: _text,
          minLines: 1,
          maxLines: 4,
          maxLength: 500,
          decoration: const InputDecoration(hintText: 'Nhập câu', border: OutlineInputBorder()),
        ),
        const SizedBox(height: 8),
        SegmentedButton<String>(
          segments: const [
            ButtonSegment(value: 'vi', label: Text('Tiếng Việt')),
            ButtonSegment(value: 'en', label: Text('Tiếng Anh')),
          ],
          selected: {_lang},
          onSelectionChanged: (s) => setState(() => _lang = s.first),
        ),
        const SizedBox(height: 8),
        FilledButton.icon(
          key: const Key('say'),
          onPressed: _sending ? null : _say,
          icon: const Icon(Icons.record_voice_over),
          label: const Text('Robot nói'),
        ),
        if (widget.onWifiSetup != null) ...[
          const SizedBox(height: 24),
          ListTile(
            key: const Key('wifi-setup'),
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.bluetooth),
            title: const Text('Cài WiFi cho robot'),
            subtitle: const Text('Qua Bluetooth, khi robot đang ở chế độ cài đặt'),
            trailing: const Icon(Icons.chevron_right),
            onTap: widget.onWifiSetup,
          ),
        ],
      ],
    );
  }
}
