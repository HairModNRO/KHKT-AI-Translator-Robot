import 'package:flutter_test/flutter_test.dart';
import 'package:translator/api/languages.dart';

void main() {
  test('guest languages are the 14 server codes, say adds Vietnamese first', () {
    expect(guestLanguages, ['en', 'zh', 'ja', 'ko', 'fr', 'de', 'es', 'ru', 'th', 'id', 'hi', 'ar', 'it', 'pt']);
    expect(sayLanguages, ['vi', ...guestLanguages]);
  });

  test('names are Vietnamese, unknown codes are shown upper-case', () {
    expect(languageName('vi'), 'Tiếng Việt');
    expect(languageName('en'), 'Tiếng Anh');
    expect(languageName('ko'), 'Tiếng Hàn');
    expect(languageName('es'), 'Tiếng Tây Ban Nha');
    expect(languageName('und'), 'UND');
    for (final code in sayLanguages) {
      expect(languageName(code), startsWith('Tiếng '));
    }
  });
}
