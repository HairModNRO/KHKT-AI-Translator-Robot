import 'dart:typed_data';

class ImaAdpcm {
  static const _steps = [
    7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
    107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
    876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428,
    4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350,
    22385, 24623, 27086, 29794, 32767,
  ];
  static const _indexShift = [-1, -1, -1, -1, 2, 4, 6, 8];

  static Uint8List encode(Int16List pcm) {
    final out = Uint8List((pcm.length + 1) ~/ 2);
    final s = _State();
    for (var i = 0; i < pcm.length; i++) {
      final step = _steps[s.idx];
      var diff = pcm[i] - s.pred;
      var code = 0;
      if (diff < 0) {
        code = 8;
        diff = -diff;
      }
      if (diff >= step) {
        code |= 4;
        diff -= step;
      }
      if (diff >= step >> 1) {
        code |= 2;
        diff -= step >> 1;
      }
      if (diff >= step >> 2) code |= 1;
      s.next(code);
      out[i >> 1] |= (i & 1) == 0 ? code : code << 4;
    }
    return out;
  }

  static Int16List decode(Uint8List data) {
    final out = Int16List(data.length * 2);
    final s = _State();
    for (var i = 0; i < data.length; i++) {
      out[2 * i] = s.next(data[i] & 15);
      out[2 * i + 1] = s.next(data[i] >> 4);
    }
    return out;
  }
}

class _State {
  int pred = 0;
  int idx = 0;

  int next(int code) {
    final step = ImaAdpcm._steps[idx];
    var d = step >> 3;
    if ((code & 4) != 0) d += step;
    if ((code & 2) != 0) d += step >> 1;
    if ((code & 1) != 0) d += step >> 2;
    pred = ((code & 8) != 0 ? pred - d : pred + d).clamp(-32768, 32767);
    idx = (idx + ImaAdpcm._indexShift[code & 7]).clamp(0, 88);
    return pred;
  }
}
