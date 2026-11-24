import 'dart:math';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:translator/offline/ima_adpcm.dart';

void main() {
  test('encode matches the C# reference', () {
    final pcm = Int16List.fromList([0, 1000, -1000, 32767, -32768, 500, 0, 0, 1234]);
    expect(ImaAdpcm.encode(pcm), [112, 127, 127, 10, 7]);
  });

  test('decode matches the C# reference', () {
    expect(ImaAdpcm.decode(Uint8List.fromList([112, 127, 127, 10, 7])), [0, 11, -19, 44, -92, 201, -9, 29, 550, 624]);
  });

  test('sine round trip stays close', () {
    final pcm = Int16List.fromList(List.generate(1600, (i) => (8000 * sin(2 * pi * 440 * i / 16000)).round()));
    final back = ImaAdpcm.decode(ImaAdpcm.encode(pcm));
    expect(back.length, 1600);
    var err = 0.0;
    for (var i = 200; i < 1600; i++) {
      err += (back[i] - pcm[i]).abs();
    }
    expect(err / 1400, lessThan(400));
  });
}
