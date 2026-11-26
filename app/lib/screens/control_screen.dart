import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/languages.dart';
import '../api/models.dart';
import '../push/push_settings.dart';

class ControlScreen extends StatefulWidget {
  const ControlScreen({super.key, required this.api, this.push, this.onWifiSetup, this.onOfflineMode, this.onOfflineCheck, this.onSettings});

  final ApiClient api;
  final PushSettings? push;
  final VoidCallback? onWifiSetup;
  final VoidCallback? onOfflineMode;
  final VoidCallback? onOfflineCheck;
  final ValueChanged<RobotSettings>? onSettings;

  @override
  State<ControlScreen> createState() => _ControlScreenState();
}

class _ControlScreenState extends State<ControlScreen> {
  final _text = TextEditingController();
  RobotSettings _settings = const RobotSettings(volume: 100, direction: 'auto');
  double _volume = 100;
  bool _sending = false;
  TextResult? _spoken;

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

  void _set(RobotSettings s) {
    setState(() {
      _settings = s;
      _volume = s.volume.toDouble();
    });
    widget.onSettings?.call(s);
  }

  Future<void> _loadRobot() async {
    try {
      final info = await widget.api.getRobot(defaultRobotId);
      if (mounted) _set(info.settings);
    } on ApiException catch (e) {
      _show(e.message);
    }
  }

  Future<void> _apply({int? volume, String? direction, String? target, String? pairA, String? pairB}) async {
    try {
      final s = await widget.api.putSettings(defaultRobotId,
          volume: volume, direction: direction, target: target, pairA: pairA, pairB: pairB);
      if (mounted) _set(s);
    } on ApiException catch (e) {
      if (mounted) setState(() => _volume = _settings.volume.toDouble());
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

  Future<void> _speak() async {
    final text = _text.text.trim();
    if (text.isEmpty) {
      _show('Nhập câu cần nói');
      return;
    }
    setState(() => _sending = true);
    try {
      final r = await widget.api.speakText(defaultRobotId, text);
      if (mounted) setState(() => _spoken = r);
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

  DropdownButton<String> _picker(String key, String value, Iterable<String> codes, ValueChanged<String> onPick) =>
      DropdownButton<String>(
        key: Key(key),
        isExpanded: true,
        value: value,
        items: [for (final code in codes) DropdownMenuItem(value: code, child: Text(languageName(code)))],
        onChanged: (code) {
          if (code != null && code != value) onPick(code);
        },
      );

  @override
  Widget build(BuildContext context) {
    final title = Theme.of(context).textTheme.titleMedium;
    final s = _settings;
    final fromVi = s.direction == 'from-vi';
    final pair = s.direction == 'pair';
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
          key: const Key('mode'),
          segments: [
            const ButtonSegment(value: 'auto', label: Text('Tự động')),
            ButtonSegment(value: 'from-vi', label: Text(fromVi ? 'Việt → ${shortLanguageName(s.target)}' : 'Việt → …')),
            ButtonSegment(
                value: 'pair',
                label: Text(pair ? '${shortLanguageName(s.pairA)} ⇄ ${shortLanguageName(s.pairB)}' : '… ⇄ …')),
          ],
          selected: {s.direction},
          onSelectionChanged: (v) => _apply(direction: v.first),
        ),
        if (fromVi) ...[
          const SizedBox(height: 12),
          Text('Ngôn ngữ của khách', style: title),
          _picker('target', s.target, guestLanguages, (c) => _apply(target: c)),
        ],
        if (pair) ...[
          const SizedBox(height: 12),
          Text('Ngôn ngữ 1', style: title),
          _picker('pair-a', s.pairA, allLanguages.where((c) => c != s.pairB), (c) => _apply(pairA: c)),
          const SizedBox(height: 8),
          Text('Ngôn ngữ 2', style: title),
          _picker('pair-b', s.pairB, allLanguages.where((c) => c != s.pairA), (c) => _apply(pairB: c)),
        ],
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
        Text('Phiên dịch cho người khiếm thính', style: title),
        const SizedBox(height: 8),
        TextField(
          key: const Key('deaf-text'),
          controller: _text,
          minLines: 1,
          maxLines: 4,
          maxLength: 500,
          decoration: const InputDecoration(hintText: 'Nhập câu cần nói', border: OutlineInputBorder()),
        ),
        const SizedBox(height: 8),
        FilledButton.icon(
          key: const Key('speak'),
          onPressed: _sending ? null : _speak,
          icon: const Icon(Icons.record_voice_over),
          label: const Text('Robot nói'),
        ),
        if (_spoken != null)
          Padding(
            padding: const EdgeInsets.only(top: 8),
            child: Text('Robot đã đọc (${languageName(_spoken!.targetLang)}): ${_spoken!.translation}',
                key: const Key('spoken')),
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
        if (widget.onOfflineMode != null)
          ListTile(
            key: const Key('offline-mode'),
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.wifi_tethering),
            title: const Text('Chế độ offline'),
            subtitle: const Text('Dịch Việt – Anh bằng iPhone qua hotspot, không cần Internet'),
            trailing: const Icon(Icons.chevron_right),
            onTap: widget.onOfflineMode,
          ),
        if (widget.onOfflineCheck != null)
          ListTile(
            key: const Key('offline-check'),
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.wifi_off),
            title: const Text('Kiểm tra offline'),
            subtitle: const Text('Nghe, dịch, đọc ngay trên iPhone khi không có Internet'),
            trailing: const Icon(Icons.chevron_right),
            onTap: widget.onOfflineCheck,
          ),
      ],
    );
  }
}
