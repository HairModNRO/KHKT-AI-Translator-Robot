import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/api/connection.dart';
import 'package:translator/storage/connection_store.dart';

void main() {
  test('saves, loads and clears the connection', () async {
    FlutterSecureStorage.setMockInitialValues({});
    final store = ConnectionStore();
    expect(await store.load(), isNull);
    await store.save(const Connection('http://vps:14445', 'k1'));
    final loaded = await store.load();
    expect(loaded?.baseUrl, 'http://vps:14445');
    expect(loaded?.key, 'k1');
    await store.clear();
    expect(await store.load(), isNull);
  });
}
