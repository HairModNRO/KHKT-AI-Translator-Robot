#include <rv_display.h>
#include <rv_pins.h>
#include <rv_selftest.h>
#include <rv_testkit.h>
#include <rv_touch.h>

void setup() {
  Serial.begin(115200);
  delay(500);
  bool ok = touchSelfTest(testLog);
  Serial.println(ok ? "T2 tu kiem DAT" : "T2 tu kiem LOI");
  Serial.println("Thu tay: giu 1 giay -> Down TalkStart TalkEnd | cham 1 lan -> Down Cancel Hint");
  Serial.println("         cham nhanh 2 lan -> ... SwitchMic | cham nhanh 5 lan -> ... WifiSetup");
  Serial.printf("Cham nhanh = duoi %u ms; cac lan cham cach nhau duoi %u ms\n", (unsigned)TouchLogic::HOLD_MS,
                (unsigned)TouchLogic::GAP_MS);
  displayBegin();
  displaySetScreen(Screen::Ready, ok ? "Tự kiểm ĐẠT – chạm thử" : "Tự kiểm LỖI");
  touchBegin(PIN_TOUCH);
}

void loop() {
  TouchEvent e = touchPoll();
  if (e != TouchEvent::None) {
    Serial.printf("[%lu] %s\n", (unsigned long)millis(), touchEventName(e));
    if (e != TouchEvent::Down && e != TouchEvent::Cancel) displayToast(touchEventName(e));
  }
  displayLoop();
}
