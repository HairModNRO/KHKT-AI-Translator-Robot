import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:web_socket_channel/web_socket_channel.dart';

import '../api/connection.dart';
import '../api/models.dart';

class LiveSocket {
  LiveSocket(this.stream, this.ready, this.close);

  final Stream<dynamic> stream;
  final Future<void> ready;
  final Future<void> Function() close;
}

typedef LiveConnector = LiveSocket Function(Uri uri);

LiveSocket connectWebSocket(Uri uri) {
  final channel = WebSocketChannel.connect(uri);
  return LiveSocket(channel.stream, channel.ready, () => channel.sink.close());
}

class LiveEvents extends ChangeNotifier {
  LiveEvents(
    this.connection, {
    this.robotId = defaultRobotId,
    LiveConnector? connector,
    this.retryDelay = const Duration(seconds: 3),
    this.maxRetryDelay = const Duration(seconds: 60),
  }) : _connector = connector ?? connectWebSocket;

  static const maxItems = 200;

  final Connection connection;
  final String robotId;
  final Duration retryDelay;
  final Duration maxRetryDelay;
  final LiveConnector _connector;
  final List<Utterance> items = [];
  RobotStatus? status;
  bool connected = false;

  LiveSocket? _socket;
  StreamSubscription<dynamic>? _subscription;
  Timer? _retry;
  Duration? _nextDelay;
  Duration get currentRetryDelay => _nextDelay ?? retryDelay;
  bool _disposed = false;

  void start() {
    if (_socket != null || _disposed) return;
    final socket = _connector(connection.liveUri);
    _socket = socket;
    _subscription = socket.stream.listen(
      _onMessage,
      onError: (Object _) => _lost(socket),
      onDone: () => _lost(socket),
    );
    socket.ready.then((_) => _opened(socket), onError: (Object _) => _lost(socket));
  }

  void _opened(LiveSocket socket) {
    if (_socket != socket || connected) return;
    connected = true;
    _nextDelay = null;
    notifyListeners();
  }

  void _onMessage(dynamic data) {
    if (data is! String) return;
    final Object? decoded;
    try {
      decoded = jsonDecode(data);
    } on FormatException {
      return;
    }
    if (decoded is! Map<String, dynamic> || decoded['robot'] != robotId) return;
    final RobotStatus? newStatus;
    final Utterance? utterance;
    try {
      if (decoded['type'] == 'state') {
        newStatus = RobotStatus.fromJson(decoded);
        utterance = null;
      } else if (decoded['type'] == 'utterance') {
        utterance = Utterance.fromJson(decoded);
        newStatus = null;
      } else {
        return;
      }
    } on Object {
      return;
    }
    connected = true;
    _nextDelay = null;
    if (newStatus != null) status = newStatus;
    if (utterance != null) {
      items.insert(0, utterance);
      if (items.length > maxItems) items.removeLast();
    }
    notifyListeners();
  }

  void _lost(LiveSocket socket) {
    if (_socket != socket) return;
    _subscription?.cancel();
    _subscription = null;
    _socket = null;
    socket.close().ignore();
    if (connected) {
      connected = false;
      notifyListeners();
    }
    if (!_disposed) {
      final delay = currentRetryDelay;
      _nextDelay = delay * 2 > maxRetryDelay ? maxRetryDelay : delay * 2;
      _retry = Timer(delay, start);
    }
  }

  void addLocal(Utterance u) {
    if (_disposed) return;
    items.insert(0, u);
    if (items.length > maxItems) items.removeLast();
    notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    _retry?.cancel();
    _subscription?.cancel();
    _socket?.close().ignore();
    _socket = null;
    super.dispose();
  }
}
