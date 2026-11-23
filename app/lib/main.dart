import 'package:flutter/material.dart';

import 'api/connection.dart';
import 'screens/connect_screen.dart';
import 'screens/home_screen.dart';
import 'storage/connection_store.dart';

void main() => runApp(TranslatorApp(store: ConnectionStore()));

class TranslatorApp extends StatefulWidget {
  const TranslatorApp({super.key, required this.store});

  final ConnectionStore store;

  @override
  State<TranslatorApp> createState() => _TranslatorAppState();
}

class _TranslatorAppState extends State<TranslatorApp> {
  Connection? _connection;
  bool _loading = true;

  @override
  void initState() {
    super.initState();
    _restore();
  }

  Future<void> _restore() async {
    final saved = await widget.store.load();
    if (!mounted) return;
    setState(() {
      _connection = saved;
      _loading = false;
    });
  }

  Future<void> _disconnect() async {
    await widget.store.clear();
    if (!mounted) return;
    setState(() => _connection = null);
  }

  @override
  Widget build(BuildContext context) {
    final connection = _connection;
    return MaterialApp(
      title: 'Robot phiên dịch',
      theme: ThemeData(colorSchemeSeed: Colors.teal),
      home: _loading
          ? const Scaffold(body: Center(child: CircularProgressIndicator()))
          : connection == null
              ? ConnectScreen(store: widget.store, onConnected: (c) => setState(() => _connection = c))
              : HomeScreen(connection: connection, onDisconnect: _disconnect),
    );
  }
}
