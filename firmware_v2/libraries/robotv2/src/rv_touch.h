#pragma once
#include <stdint.h>

enum class TouchEvent : uint8_t { None, Down, TalkStart, TalkEnd, Cancel, Hint, SwitchMic, WifiSetup };

struct TouchLogic {
  static constexpr uint32_t DEBOUNCE_MS = 20, HOLD_MS = 600, GAP_MS = 600, MAX_TALK_MS = 30000;
  static constexpr uint8_t SETUP_TAPS = 5;
  bool raw = false, stable = false, talking = false, spent = false;
  uint32_t rawSince = 0, downAt = 0, upAt = 0;
  uint8_t taps = 0;
  TouchEvent update(uint32_t now, bool level);
};

const char* touchEventName(TouchEvent e);
void touchBegin(int pin);
TouchEvent touchPoll();
