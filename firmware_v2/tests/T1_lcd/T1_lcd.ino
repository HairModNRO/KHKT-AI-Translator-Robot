#include <rv_display.h>

static const char* const SCREEN_NAMES[] = {"Khoi dong", "Vao WiFi", "Ket noi lai", "San sang",
                                           "Dang nghe", "Dang dich", "Dang noi",  "Cai WiFi"};
constexpr int SCREEN_COUNT = sizeof(SCREEN_NAMES) / sizeof(SCREEN_NAMES[0]);

void setup() {
  Serial.begin(115200);
  delay(500);
  displayBegin();
  char label[48];
  snprintf(label, sizeof(label), "%s đảo %d %s", RV_LCD_ILI9341 ? "ILI9341" : "ST7789", RV_LCD_INVERT, RV_LCD_BGR ? "BGR" : "RGB");
  displayTestPattern(label);
  Serial.printf("T1 %s: tu tren xuong phai la DO, XANH LA, XANH DUONG, TRANG, VANG; chu tieng Viet du dau\n", label);
  Serial.println("Do va xanh duong doi cho nhau -> build lai them -DRV_LCD_BGR=1");
  delay(6000);
}

void loop() {
  static uint32_t lastSwitch = 0;
  static int i = 0;
  if (millis() - lastSwitch > 2500) {
    lastSwitch = millis();
    StatusInfo s = {-50 - (i % 5) * 10, i % 2 ? "iPhone" : "VPS", (bool)(i % 2), 100 - (i * 13) % 100, i % 3 == 0};
    displaySetScreen((Screen)(i % SCREEN_COUNT), "Giữ nút để nói");
    displaySetStatus(s);
    if (i % 3 == 2) displayToast("Đã chuyển: Mic cài áo");
    Serial.printf("man %s | song %d dBm | %s | %s | pin %d%%%s%s\n", SCREEN_NAMES[i % SCREEN_COUNT], s.rssi, s.link,
                  s.wireless ? "Mic cai ao" : "Mic may", s.battery, s.lowBattery ? " | nhap nhay Pin yeu" : "",
                  i % 3 == 2 ? " | thong bao 2 giay" : "");
    i++;
  }
  displaySetLevel(-30 + 28 * sinf(millis() / 300.0f), millis() % 30000);
  displayLoop();
}
