import 'package:unorm_dart/unorm_dart.dart' as unorm;

class PhraseText {
  static final _gap = RegExp(r'[^\p{L}\p{N}]+', unicode: true);

  static String normalize(String text) => unorm.nfc(text).toLowerCase().replaceAll(_gap, ' ').trim();
}
