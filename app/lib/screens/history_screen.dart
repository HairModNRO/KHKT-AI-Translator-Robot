import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/models.dart';
import '../widgets/utterance_tile.dart';

typedef PlayAudio = Future<void> Function(int id);

class HistoryScreen extends StatefulWidget {
  const HistoryScreen({super.key, required this.api, required this.play});

  final ApiClient api;
  final PlayAudio play;

  @override
  State<HistoryScreen> createState() => _HistoryScreenState();
}

class _HistoryScreenState extends State<HistoryScreen> {
  final _search = TextEditingController();
  final List<Utterance> _items = [];
  int? _next;
  int _request = 0;
  bool _loading = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _load(reset: true));
  }

  @override
  void dispose() {
    _search.dispose();
    super.dispose();
  }

  Future<void> _load({bool reset = false}) async {
    if (_loading && !reset) return;
    final request = ++_request;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final page = await widget.api.history(robot: defaultRobotId, q: _search.text, before: reset ? null : _next);
      if (!mounted || request != _request) return;
      setState(() {
        if (reset) _items.clear();
        _items.addAll(page.items);
        _next = page.next;
      });
    } on ApiException catch (e) {
      if (mounted && request == _request) setState(() => _error = e.message);
    } finally {
      if (mounted && request == _request) setState(() => _loading = false);
    }
  }

  Future<void> _play(Utterance item) async {
    final id = item.id;
    if (id == null) return;
    try {
      await widget.play(id);
    } on Exception catch (e) {
      if (!mounted) return;
      final message = e is ApiException ? e.message : 'Không phát được âm thanh';
      ScaffoldMessenger.of(context)
        ..hideCurrentSnackBar()
        ..showSnackBar(SnackBar(content: Text(message)));
    }
  }

  Widget _footer() {
    if (_loading) {
      return const Padding(padding: EdgeInsets.all(16), child: Center(child: CircularProgressIndicator()));
    }
    if (_next != null) {
      return TextButton(key: const Key('more'), onPressed: _load, child: const Text('Tải thêm'));
    }
    return Padding(
      padding: const EdgeInsets.all(16),
      child: Center(child: Text(_items.isEmpty ? 'Chưa có lịch sử' : 'Hết lịch sử')),
    );
  }

  @override
  Widget build(BuildContext context) {
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.all(8),
          child: TextField(
            key: const Key('search'),
            controller: _search,
            textInputAction: TextInputAction.search,
            decoration: const InputDecoration(
              prefixIcon: Icon(Icons.search),
              hintText: 'Tìm trong lịch sử',
              border: OutlineInputBorder(),
            ),
            onSubmitted: (_) => _load(reset: true),
          ),
        ),
        if (_error != null)
          Padding(
            padding: const EdgeInsets.all(8),
            child: Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
          ),
        Expanded(
          child: RefreshIndicator(
            onRefresh: () => _load(reset: true),
            child: ListView.builder(
              physics: const AlwaysScrollableScrollPhysics(),
              itemCount: _items.length + 1,
              itemBuilder: (context, i) => i < _items.length
                  ? UtteranceTile(item: _items[i], onPlay: () => _play(_items[i]))
                  : _footer(),
            ),
          ),
        ),
      ],
    );
  }
}
