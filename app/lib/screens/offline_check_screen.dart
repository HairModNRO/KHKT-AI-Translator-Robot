import 'package:flutter/material.dart';

import '../offline/offline_engine.dart';
import '../offline/phrase_text.dart';
import '../offline/phrasebook_downloader.dart';

class OfflineCheckScreen extends StatefulWidget {
  const OfflineCheckScreen({super.key, required this.engine, this.downloader});

  final OfflineEngine engine;
  final PhrasebookDownloader? downloader;

  @override
  State<OfflineCheckScreen> createState() => _OfflineCheckScreenState();
}

class _OfflineCheckScreenState extends State<OfflineCheckScreen> {
  OfflineStatus? _status;
  int _count = 0;
  bool _busy = false;
  bool _recording = false;
  String? _message;
  String _heard = '';
  String _translated = '';
  String _detail = '';

  @override
  void initState() {
    super.initState();
    _refresh();
  }

  @override
  void dispose() {
    if (_recording) widget.engine.recordStop().ignore();
    super.dispose();
  }

  Future<void> _refresh() async {
    try {
      final s = await widget.engine.status();
      final c = await widget.engine.phrasebookCount();
      if (!mounted) return;
      setState(() {
        _status = s;
        _count = c;
      });
    } on Exception catch (e) {
      if (mounted) setState(() => _message = '$e');
    }
  }

  Future<void> _run(Future<void> Function() action) async {
    setState(() {
      _busy = true;
      _message = null;
    });
    try {
      await action();
    } on Exception catch (e) {
      if (mounted) setState(() => _message = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
      await _refresh();
    }
  }

  Future<void> _toggleRecord() async {
    if (!_recording) {
      await _run(() async {
        await widget.engine.recordStart();
        if (!mounted) return;
        setState(() => _recording = true);
      });
      return;
    }
    setState(() => _recording = false);
    await _run(() async {
      final e = widget.engine;
      final pcm = await e.recordStop();
      final sw = Stopwatch()..start();
      final t = await e.transcribe(pcm, const ['vi', 'en']);
      final sttMs = sw.elapsedMilliseconds;
      if (!mounted) return;
      if (t.text.isEmpty) {
        setState(() {
          _heard = '';
          _translated = '';
          _detail = 'Không nghe được câu nào ($sttMs ms)';
        });
        return;
      }
      final to = t.lang == 'vi' ? 'en' : 'vi';
      sw.reset();
      final hit = await e.lookup(PhraseText.normalize(t.text), t.lang);
      final translated = hit ?? await e.translate(t.text, t.lang, to);
      final mtMs = sw.elapsedMilliseconds;
      sw.reset();
      final speech = await e.speak(translated, to);
      final ttsMs = sw.elapsedMilliseconds;
      if (!mounted) return;
      setState(() {
        _heard = t.text;
        _translated = translated;
        _detail = '${t.lang} → $to · nghe $sttMs ms · dịch $mtMs ms${hit != null ? ' (kho câu)' : ''} · đọc $ttsMs ms';
      });
      await e.play(speech);
    });
  }

  String _pack(String v) => switch (v) {
        'installed' => 'sẵn sàng',
        'supported' => 'chưa tải',
        _ => 'không hỗ trợ',
      };

  String _engine(String v) => switch (v) {
        'dictation' => ' (bộ đọc chính tả)',
        'legacy' => ' (bộ nghe cũ)',
        _ => '',
      };

  Widget _row(String text, bool ok, {Widget? action}) => ListTile(
        leading: Icon(ok ? Icons.check_circle : Icons.cancel, color: ok ? Colors.green : Colors.red),
        title: Text(text),
        trailing: action,
      );

  @override
  Widget build(BuildContext context) {
    final s = _status;
    final installSpeech = TextButton(
        key: const Key('install-speech'),
        onPressed: _busy || _recording ? null : () => _run(() => widget.engine.install('speech')),
        child: const Text('Tải'));
    return Scaffold(
      appBar: AppBar(title: const Text('Kiểm tra offline')),
      body: s == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: [
                const Text('Bật chế độ máy bay (vẫn bật WiFi) rồi kiểm tra từng dòng.'),
                _row('Nghe tiếng Việt: ${_pack(s.speechVi)}${_engine(s.speechViEngine)}', s.speechVi == 'installed',
                    action: s.speechVi == 'supported' ? installSpeech : null),
                if (s.speechVi != 'installed')
                  const Padding(
                    key: Key('speech-vi-hint'),
                    padding: EdgeInsets.only(left: 16, bottom: 8),
                    child: Text('Nếu không tải được: Cài đặt › Cài đặt chung › Bàn phím › bật Đọc chính tả và thêm bàn phím '
                        'Tiếng Việt, chờ iPhone tải xong rồi mở lại màn này.'),
                  ),
                _row('Nghe tiếng Anh: ${_pack(s.speechEn)}${_engine(s.speechEnEngine)}', s.speechEn == 'installed',
                    action: s.speechVi != 'supported' && s.speechEn == 'supported' ? installSpeech : null),
                _row('Gói dịch Việt ↔ Anh: ${_pack(s.translation)}', s.translation == 'installed',
                    action: s.translation == 'supported'
                        ? TextButton(
                            key: const Key('install-translation'),
                            onPressed: _busy || _recording ? null : () => _run(() => widget.engine.install('translation')),
                            child: const Text('Tải'))
                        : null),
                _row('Giọng đọc Việt: ${s.voiceVi ? 'có' : 'không có'}', s.voiceVi),
                if (!s.voiceVi)
                  const Padding(
                    key: Key('voice-vi-hint'),
                    padding: EdgeInsets.only(left: 16, bottom: 8),
                    child: Text('Tải giọng Việt: Cài đặt › Trợ năng › Nội dung được đọc › Giọng nói › Tiếng Việt.'),
                  ),
                _row('Giọng đọc Anh: ${s.voiceEn ? 'có' : 'không có'}', s.voiceEn),
                _row(_count > 0 ? 'Kho câu: $_count câu' : 'Kho câu: chưa tải', _count > 0,
                    action: widget.downloader == null
                        ? null
                        : TextButton(
                            key: const Key('download-phrasebook'),
                            onPressed: _busy || _recording ? null : () => _run(() async => _count = await widget.downloader!.download()),
                            child: Text(_count > 0 ? 'Tải lại' : 'Tải'))),
                const Divider(),
                FilledButton.icon(
                  key: const Key('record'),
                  onPressed: _busy && !_recording ? null : _toggleRecord,
                  icon: Icon(_recording ? Icons.stop : Icons.mic),
                  label: Text(_recording ? 'Dừng và dịch' : 'Nói thử'),
                ),
                if (_heard.isNotEmpty) ...[
                  const SizedBox(height: 12),
                  Text(_heard, style: Theme.of(context).textTheme.titleMedium),
                  Text(_translated, style: Theme.of(context).textTheme.titleMedium),
                ],
                if (_detail.isNotEmpty) Text(_detail),
                if (_message != null) Text(_message!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
              ],
            ),
    );
  }
}
