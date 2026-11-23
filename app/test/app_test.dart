import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/main.dart';
import 'package:translator/storage/connection_store.dart';

void main() {
  testWidgets('shows the connect screen when nothing is saved', (tester) async {
    FlutterSecureStorage.setMockInitialValues({});
    await tester.pumpWidget(TranslatorApp(store: ConnectionStore()));
    await tester.pumpAndSettle();
    expect(find.text('Kết nối robot'), findsOneWidget);
  });
}
