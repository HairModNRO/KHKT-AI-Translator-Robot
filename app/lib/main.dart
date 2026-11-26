import 'dart:io';

import 'package:firebase_core/firebase_core.dart';
import 'package:flutter/material.dart';

import 'api/connection.dart';
import 'ble/flutter_blue_robot_ble.dart';
import 'ble/robot_ble.dart';
import 'offline/offline_engine.dart';
import 'push/push_settings.dart';
import 'push/push_topics.dart';
import 'screens/connect_screen.dart';
import 'screens/home_screen.dart';
import 'storage/connection_store.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  PushSettings? push;
  try {
    await Firebase.initializeApp();
    push = PushSettings(FirebasePushTopics());
    await push.load();
  } on Exception {
    push = null;
  }
  runApp(TranslatorApp(
    store: ConnectionStore(),
    push: push,
    ble: FlutterBlueRobotBle(),
    offline: Platform.isIOS ? ChannelOfflineEngine() : null,
  ));
}

class TranslatorApp extends StatefulWidget {
  const TranslatorApp({super.key, required this.store, this.push, this.ble, this.offline});

  final ConnectionStore store;
  final PushSettings? push;
  final RobotBle? ble;
  final OfflineEngine? offline;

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
              ? ConnectScreen(store: widget.store, ble: widget.ble, offlineEngine: widget.offline, onConnected: (c) => setState(() => _connection = c))
              : HomeScreen(connection: connection, onDisconnect: _disconnect, push: widget.push, ble: widget.ble, offlineEngine: widget.offline),
    );
  }
}
