#include "rv_testkit.h"

void testHalt(const char* why) {
  for (;;) {
    Serial.println(why);
    delay(2000);
  }
}

void testLog(const char* line) { Serial.println(line); }

void micMeterStep(MicSource src, const float* gains, int gainCount) {
  static const uint32_t WINDOW_MS = 200, PHASE_MS = 5000;
  static uint8_t sink[512];
  static uint32_t windowStart = 0, phaseStart = 0, samples = 0, clipsBefore = 0;
  static float peak = -120, sum = 0;
  static int phase = -1;
  uint32_t now = millis();
  if (phase < 0 || now - phaseStart >= PHASE_MS) {
    phase++;
    phaseStart = now;
    int combo = (phase / 2) % (gainCount * 2), slot = combo / gainCount;
    float gain = gains[combo % gainCount];
    audioSetMicSlot(src, slot);
    audioSetMicGain(src, gain);
    Serial.printf("=== %s | kenh %s | he so %.0f ===\n", phase % 2 ? "[NOI cach mic ~20 cm]" : "[IM LANG]", slot ? "phai" : "trai",
                  gain);
    windowStart = now;
    peak = -120;
    sum = 0;
    samples = 0;
  }
  while (audioReadAdpcm(sink, sizeof(sink))) {}
  float db = audioLevelDb();
  peak = fmaxf(peak, db);
  sum += db;
  samples++;
  if (now - windowStart >= WINDOW_MS) {
    uint32_t clips = audioClipCount();
    Serial.printf("dinh %6.1f  tb %6.1f dBFS  tran %u  rot %u\n", peak, sum / samples, clips - clipsBefore, audioDropCount());
    clipsBefore = clips;
    windowStart = now;
    peak = -120;
    sum = 0;
    samples = 0;
  }
  delay(2);
}
