import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:translator/offline/phrase_text.dart';

void main() {
  test('matches the server normalisation cases', () {
    final cases = jsonDecode(File('../server/offline/normalize_cases.json').readAsStringSync()) as List<dynamic>;
    expect(cases, isNotEmpty);
    for (final c in cases.cast<Map<String, dynamic>>()) {
      expect(PhraseText.normalize(c['in'] as String), c['out'], reason: c['in'] as String);
    }
  });
}
