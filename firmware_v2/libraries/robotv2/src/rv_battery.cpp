#include "rv_battery.h"
#include <Arduino.h>

static const float CURVE_V[] = {3.30f, 3.50f, 3.60f, 3.65f, 3.70f, 3.75f, 3.80f, 3.90f, 4.00f, 4.10f, 4.20f};
static const int CURVE_P[] = {0, 5, 10, 20, 30, 40, 50, 65, 80, 90, 100};
static const int CURVE_N = sizeof(CURVE_P) / sizeof(CURVE_P[0]);
static const uint32_t SAMPLE_EVERY_MS = 2000;
static const int SAMPLES = 16;
static const float DIVIDER = 2.0f, SMOOTH = 0.2f, PRESENT_V = 2.5f, LOW_V = 3.5f;

static int vbatPin = -1;
static float volts = 0;
static uint32_t lastMs = 0;

int batteryPercentFor(float v) {
  if (v <= CURVE_V[0]) return 0;
  if (v >= CURVE_V[CURVE_N - 1]) return 100;
  int i = 1;
  while (v > CURVE_V[i]) i++;
  float f = (v - CURVE_V[i - 1]) / (CURVE_V[i] - CURVE_V[i - 1]);
  return (int)lroundf(CURVE_P[i - 1] + f * (CURVE_P[i] - CURVE_P[i - 1]));
}

static float readVolts() {
  uint32_t sum = 0;
  for (int i = 0; i < SAMPLES; i++) sum += analogReadMilliVolts(vbatPin);
  return sum / (float)SAMPLES / 1000.0f * DIVIDER;
}

void batteryBegin(int pin) {
  vbatPin = pin;
  volts = readVolts();
  lastMs = millis();
}

void batteryLoop() {
  if (millis() - lastMs < SAMPLE_EVERY_MS) return;
  lastMs = millis();
  volts += SMOOTH * (readVolts() - volts);
}

float batteryVolts() { return volts; }
int batteryPercent() { return batteryPercentFor(volts); }
bool batteryPresent() { return volts > PRESENT_V; }
bool batteryLow() { return batteryPresent() && volts < LOW_V; }
