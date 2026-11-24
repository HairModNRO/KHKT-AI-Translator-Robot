import 'package:flutter_test/flutter_test.dart';
import 'package:translator/api/languages.dart';

void main() {
  test('guest languages are the 14 server codes, all languages add Vietnamese first', () {
    expect(guestLanguages, ['en', 'zh', 'ja', 'ko', 'fr', 'de', 'es', 'ru', 'th', 'id', 'hi', 'ar', 'it', 'pt']);
    expect(allLanguages, ['vi', ...guestLanguages]);
  });

  test('names are Vietnamese, unknown codes are shown upper-case', () {
    expect(languageName('vi'), 'Tiếng Việt');
    expect(languageName('en'), 'Tiếng Anh');
    expect(languageName('ko'), 'Tiếng Hàn');
    expect(languageName('es'), 'Tiếng Tây Ban Nha');
    expect(languageName('und'), 'UND');
    for (final code in allLanguages) {
      expect(languageName(code), startsWith('Tiếng '));
    }
  });

  test('short names drop the word Tiếng', () {
    expect(shortLanguageName('ko'), 'Hàn');
    expect(shortLanguageName('vi'), 'Việt');
    expect(shortLanguageName('und'), 'UND');
  });
}
