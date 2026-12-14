#include <rv_battery.h>
#include <rv_pins.h>
#include <rv_selftest.h>
#include <rv_testkit.h>

void setup() {
  Serial.begin(115200);
  delay(500);
  Serial.println(batterySelfTest(testLog) ? "T3 tu kiem DAT" : "T3 tu kiem LOI");
  Serial.println("Thu tay: do dien ap B+ (J12 chan 2) bang dong ho, so voi dong 'pin' ben duoi; lech <= 0,05 V");
  batteryBegin(PIN_VBAT);
}

void loop() {
  batteryLoop();
  static uint32_t lastPrint = 0;
  if (millis() - lastPrint >= 1000) {
    lastPrint = millis();
    Serial.printf("pin %.3f V  %d%%  %s%s\n", batteryVolts(), batteryPercent(), batteryPresent() ? "" : "KHONG CO PIN ",
                  batteryLow() ? "YEU" : "");
  }
}
