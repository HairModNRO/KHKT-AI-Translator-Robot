#include "rv_touch.h"
#include <Arduino.h>

TouchEvent TouchLogic::update(uint32_t now, bool level) {
  if (level != raw) {
    raw = level;
    rawSince = now;
  }
  if (raw != stable && now - rawSince >= DEBOUNCE_MS) {
    stable = raw;
    if (stable) {
      downAt = now;
      return TouchEvent::Down;
    }
    if (talking) {
      talking = false;
      return TouchEvent::TalkEnd;
    }
    if (spent) {
      spent = false;
      return TouchEvent::None;
    }
    taps++;
    upAt = now;
    return TouchEvent::Cancel;
  }
  if (stable) {
    if (!talking && !spent && now - downAt >= HOLD_MS) {
      talking = true;
      taps = 0;
      return TouchEvent::TalkStart;
    }
    if (talking && now - downAt >= MAX_TALK_MS) {
      talking = false;
      spent = true;
      return TouchEvent::TalkEnd;
    }
    return TouchEvent::None;
  }
  if (taps && now - upAt >= GAP_MS) {
    uint8_t n = taps;
    taps = 0;
    if (n == 1) return TouchEvent::Hint;
    if (n == 2) return TouchEvent::SwitchMic;
    if (n >= SETUP_TAPS) return TouchEvent::WifiSetup;
  }
  return TouchEvent::None;
}

const char* touchEventName(TouchEvent e) {
  static const char* names[] = {"None", "Down", "TalkStart", "TalkEnd", "Cancel", "Hint", "SwitchMic", "WifiSetup"};
  return names[(uint8_t)e];
}

#ifdef ARDUINO
static TouchLogic logic;
static int touchPin = -1;
static QueueHandle_t events = nullptr;

static void touchTask(void*) {
  for (;;) {
    TouchEvent e = logic.update(millis(), digitalRead(touchPin) == HIGH);
    if (e != TouchEvent::None) xQueueSend(events, &e, 0);
    vTaskDelay(pdMS_TO_TICKS(2));
  }
}

void touchBegin(int pin) {
  touchPin = pin;
  pinMode(pin, INPUT);
  events = xQueueCreate(32, sizeof(TouchEvent));
  xTaskCreatePinnedToCore(touchTask, "touch", 2048, nullptr, 3, nullptr, 1);
}

TouchEvent touchPoll() {
  TouchEvent e = TouchEvent::None;
  if (events) xQueueReceive(events, &e, 0);
  return e;
}
#endif
