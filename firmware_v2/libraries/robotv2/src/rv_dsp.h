#pragma once
#include <Arduino.h>

constexpr uint32_t DSP_FS = 16000;

inline const int16_t ADPCM_STEP[89] = {
  7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
  107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
  876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428,
  4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350,
  22385, 24623, 27086, 29794, 32767};
inline const int8_t ADPCM_IDX[8] = {-1, -1, -1, -1, 2, 4, 6, 8};

struct Adpcm {
  int pred = 0, idx = 0;
  void reset() { pred = idx = 0; }
  int16_t decode(uint8_t code) {
    int step = ADPCM_STEP[idx], d = step >> 3;
    if (code & 4) d += step;
    if (code & 2) d += step >> 1;
    if (code & 1) d += step >> 2;
    pred = constrain((code & 8) ? pred - d : pred + d, -32768, 32767);
    idx = constrain(idx + ADPCM_IDX[code & 7], 0, 88);
    return (int16_t)pred;
  }
  uint8_t encode(int16_t x) {
    int step = ADPCM_STEP[idx], diff = x - pred;
    uint8_t code = 0;
    if (diff < 0) { code = 8; diff = -diff; }
    if (diff >= step) { code |= 4; diff -= step; }
    if (diff >= step >> 1) { code |= 2; diff -= step >> 1; }
    if (diff >= step >> 2) code |= 1;
    decode(code);
    return code;
  }
};

struct Biquad {
  float b0, b1, b2, a1, a2, x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  void hp(float fc, float q) {
    const float w = 2.0f * PI * fc / DSP_FS, c = cosf(w), al = sinf(w) / (2.0f * q), a0 = 1.0f + al;
    b0 = b2 = (1.0f + c) / 2.0f / a0; b1 = -(1.0f + c) / a0; a1 = -2.0f * c / a0; a2 = (1.0f - al) / a0;
  }
  void reset() { x1 = x2 = y1 = y2 = 0; }
  inline float run(float x) {
    float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x; y2 = y1; y1 = y;
    return y;
  }
};

struct Hpf4 {
  Biquad s1, s2;
  Hpf4(float fc) { s1.hp(fc, 0.5412f); s2.hp(fc, 1.3066f); }
  void reset() { s1.reset(); s2.reset(); }
  inline float run(float x) { return s2.run(s1.run(x)); }
};

struct Limiter {
  static const int LA = 32;
  float buf[LA] = {0}, ceil_, env = 0, g = 1, rel, att;
  int pos = 0;
  Limiter(float ceiling, float releaseMs) : ceil_(ceiling) {
    rel = expf(-1000.0f / (releaseMs * DSP_FS));
    att = 1.0f - expf(-4.0f / LA);
  }
  void reset() { memset(buf, 0, sizeof(buf)); pos = 0; env = 0; g = 1; }
  inline float run(float x) {
    float a = fabsf(x);
    env = a > env ? a : env * rel;
    float t = env > ceil_ ? ceil_ / env : 1.0f;
    g += (t - g) * (t < g ? att : 1.0f - rel);
    float y = buf[pos] * g;
    buf[pos] = x;
    if (++pos == LA) pos = 0;
    return y;
  }
};

inline int16_t s16(float v) {
  if (v >= 32767.0f) return 32767;
  if (v <= -32768.0f) return -32768;
  return (int16_t)(v + (v >= 0 ? 0.5f : -0.5f));
}
