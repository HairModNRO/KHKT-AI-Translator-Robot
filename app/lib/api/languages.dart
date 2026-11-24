const guestLanguages = ['en', 'zh', 'ja', 'ko', 'fr', 'de', 'es', 'ru', 'th', 'id', 'hi', 'ar', 'it', 'pt'];

const allLanguages = ['vi', ...guestLanguages];

const _names = {
  'vi': 'Tiếng Việt',
  'en': 'Tiếng Anh',
  'zh': 'Tiếng Trung',
  'ja': 'Tiếng Nhật',
  'ko': 'Tiếng Hàn',
  'fr': 'Tiếng Pháp',
  'de': 'Tiếng Đức',
  'es': 'Tiếng Tây Ban Nha',
  'ru': 'Tiếng Nga',
  'th': 'Tiếng Thái',
  'id': 'Tiếng Indonesia',
  'hi': 'Tiếng Hindi',
  'ar': 'Tiếng Ả Rập',
  'it': 'Tiếng Ý',
  'pt': 'Tiếng Bồ Đào Nha',
};

String languageName(String code) => _names[code] ?? code.toUpperCase();

String shortLanguageName(String code) => languageName(code).replaceFirst('Tiếng ', '');
