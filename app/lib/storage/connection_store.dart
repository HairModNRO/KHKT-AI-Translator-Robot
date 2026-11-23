import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../api/connection.dart';

class ConnectionStore {
  ConnectionStore([FlutterSecureStorage? storage]) : _storage = storage ?? const FlutterSecureStorage();

  static const _urlKey = 'base_url';
  static const _appKey = 'app_key';

  final FlutterSecureStorage _storage;

  Future<Connection?> load() async {
    final url = await _storage.read(key: _urlKey);
    final key = await _storage.read(key: _appKey);
    if (url == null || key == null) return null;
    return Connection(url, key);
  }

  Future<void> save(Connection c) async {
    await _storage.write(key: _urlKey, value: c.baseUrl);
    await _storage.write(key: _appKey, value: c.key);
  }

  Future<void> clear() async {
    await _storage.delete(key: _urlKey);
    await _storage.delete(key: _appKey);
  }
}
