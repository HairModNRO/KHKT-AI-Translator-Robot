#include <WiFi.h>
#include <HTTPClient.h>
#include <ESP_I2S.h>
#include "esp_system.h"
#include "secrets.h"

const int SPK_BCLK = 18, SPK_LRC = 19, SPK_DIN = 21;
const int LED_RED = 16, LED_GREEN = 17;
const uint32_t FS = 16000;
const uint32_t PERIOD_MS = 5000, LOAD_MS = 2000, PROBE_MS = 250;
const bool USE_WIFI = false;

I2SClass spk;
volatile int level = 100;
volatile int baseLevel = 30;
volatile float hz = 200;
volatile bool loadOn = false;
volatile uint32_t wifiDrops = 0;
volatile uint32_t badUntil = 0;

struct Stat {
  uint32_t sent = 0, ok = 0, sum = 0, worst = 0, edgeFail = 0;
  void reset() { sent = ok = sum = worst = edgeFail = 0; }
  void add(int ms, bool edge) {
    sent++;
    if (ms < 0) {
      if (edge) edgeFail++;
      return;
    }
    ok++;
    sum += ms;
    if ((uint32_t)ms > worst) worst = ms;
  }
};

Stat quiet, load;
uint32_t cycle = 0;

const char* resetName(esp_reset_reason_t r) {
  switch (r) {
    case ESP_RST_POWERON: return "BAT NGUON";
    case ESP_RST_EXT: return "NUT RESET";
    case ESP_RST_SW: return "PHAN MEM";
    case ESP_RST_PANIC: return "TREO / LOI CHUONG TRINH";
    case ESP_RST_INT_WDT:
    case ESP_RST_TASK_WDT:
    case ESP_RST_WDT: return "WATCHDOG (TREO)";
    case ESP_RST_BROWNOUT: return "SUT AP (BROWNOUT)";
    case ESP_RST_DEEPSLEEP: return "THUC DAY";
    default: return "KHONG RO";
  }
}

void audioTask(void*) {
  static int16_t buf[256 * 2];
  float ph = 0;
  for (;;) {
    float amp = (loadOn ? level : baseLevel) / 100.0f * 32000.0f;
    float step = 2.0f * PI * hz / FS;
    for (int i = 0; i < 256; i++) {
      int16_t s = (int16_t)(amp * sinf(ph));
      ph += step;
      if (ph > 2.0f * PI) ph -= 2.0f * PI;
      buf[i * 2] = buf[i * 2 + 1] = s;
    }
    spk.write((uint8_t*)buf, sizeof(buf));
  }
}

int probe() {
  if (WiFi.status() != WL_CONNECTED) return -1;
  HTTPClient http;
  http.setConnectTimeout(1500);
  http.setTimeout(1500);
  uint32_t t = millis();
  if (!http.begin(String("http://") + SERVER_HOST + ":" + SERVER_PORT + "/health")) return -1;
  int code = http.GET();
  int ms = millis() - t;
  http.end();
  return code == 200 ? ms : -1;
}

void printStat(const char* name, Stat& s) {
  uint32_t avg = s.ok ? s.sum / s.ok : 0;
  Serial.printf("%s tra loi %u/%u (hong ngay luc chuyen muc: %u), tb %u ms, cham nhat %u ms", name, s.ok, s.sent, s.edgeFail, avg, s.worst);
}

void readCommand() {
  if (!Serial.available()) return;
  String c = Serial.readStringUntil('\n');
  c.trim();
  if (c.startsWith("b")) {
    int v = c.substring(1).toInt();
    if (v >= 0 && v <= 100) baseLevel = v;
  } else if (c.startsWith("f")) {
    float f = c.substring(1).toFloat();
    if (f >= 50 && f <= 5000) hz = f;
  } else if (c.length()) {
    int v = c.toInt();
    if (v >= 0 && v <= 100) level = v;
  }
  Serial.printf("[LENH] nen %d%%, dot ngot %d%%, tan so %.0f Hz\n", baseLevel, level, hz);
}

void ledTask(void*) {
  for (;;) {
    bool bad = (int32_t)(badUntil - millis()) > 0;
    if (bad) digitalWrite(LED_GREEN, (millis() / 80) % 2);
    else digitalWrite(LED_GREEN, WiFi.status() == WL_CONNECTED);
    vTaskDelay(pdMS_TO_TICKS(20));
  }
}

void setup() {
  Serial.begin(115200);
  delay(300);
  pinMode(LED_RED, OUTPUT);
  pinMode(LED_GREEN, OUTPUT);
  Serial.println("\n===== T6: TEST NGUON / SUT AP =====");
  Serial.printf("[KHOI DONG] ly do lan khoi dong nay: %s\n", resetName(esp_reset_reason()));
  Serial.printf("[RAM] con trong %u byte\n", ESP.getFreeHeap());

  if (USE_WIFI) {
    WiFi.mode(WIFI_STA);
    WiFi.setSleep(false);
    WiFi.onEvent([](WiFiEvent_t e, WiFiEventInfo_t) { if (e == ARDUINO_EVENT_WIFI_STA_DISCONNECTED) wifiDrops = wifiDrops + 1; });
    WiFi.begin(WIFI_SSID, WIFI_PASS);
    WiFi.setTxPower(WIFI_POWER_8_5dBm);
    Serial.print("[WIFI] dang noi");
    while (WiFi.status() != WL_CONNECTED) {
      delay(250);
      Serial.print(".");
    }
    Serial.printf("\n[WIFI] OK, IP %s, song %d dBm\n", WiFi.localIP().toString().c_str(), WiFi.RSSI());
  } else {
    WiFi.mode(WIFI_OFF);
    btStop();
    Serial.println("[WIFI] DA TAT WiFi + Bluetooth, chi test loa");
  }

  spk.setPort(I2S_NUM_1);
  spk.setPins(SPK_BCLK, SPK_LRC, SPK_DIN);
  if (!spk.begin(I2S_MODE_STD, FS, I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S");
    while (true) delay(1000);
  }
  xTaskCreatePinnedToCore(audioTask, "audio", 4096, nullptr, 3, nullptr, 1);
  xTaskCreatePinnedToCore(ledTask, "led", 2048, nullptr, 1, nullptr, 0);

  Serial.println("Moi 5 giay: 3 giay loa NHE (nen), roi DOT NGOT len muc cao 2 giay.");
  Serial.println("Go so 0-100 = muc cao, b30 = muc nen, f200 = tan so.");
}

void loop() {
  readCommand();
  uint32_t t = millis() % PERIOD_MS;
  bool wantLoad = t >= PERIOD_MS - LOAD_MS;
  static uint32_t phaseStart = 0;
  if (wantLoad != loadOn) {
    loadOn = wantLoad;
    phaseStart = millis();
    digitalWrite(LED_RED, loadOn);
    if (!loadOn && !USE_WIFI) {
      cycle++;
      Serial.printf("[CHU KY %u] nen %d%% -> dot ngot %d%% (WiFi tat)\n", cycle, baseLevel, level);
    } else if (!loadOn) {
      cycle++;
      Serial.printf("[CHU KY %u] ", cycle);
      Serial.printf("NEN %d%%:", baseLevel);
      printStat("", quiet);
      Serial.printf(" | DOT NGOT %d%%:", level);
      printStat("", load);
      Serial.printf(" | song %d dBm | WiFi rot %u lan | RAM %u\n", WiFi.RSSI(), wifiDrops, ESP.getFreeHeap());
      bool loadBad = load.ok < load.sent || load.worst > 300;
      bool quietBad = quiet.ok < quiet.sent || quiet.worst > 300;
      if (load.edgeFail + quiet.edgeFail > 0) Serial.println("   -> hong NGAY LUC DOI MUC: nghi SUT AP tuc thoi");
      else if (loadBad && !quietBad) Serial.println("   -> chi xau khi loa to: nghi nguon yeu");
      else if (quietBad && !loadBad) Serial.println("   -> xau ca luc loa nhe: nghi WIFI / anten / day");
      else if (quietBad && loadBad) Serial.println("   -> xau ca hai: WiFi kem, kiem tra them");
      quiet.reset();
      load.reset();
    }
  }
  if (!USE_WIFI) {
    delay(PROBE_MS);
    return;
  }
  static uint32_t lastReconnect = 0;
  if (WiFi.status() != WL_CONNECTED && millis() - lastReconnect > 3000) {
    lastReconnect = millis();
    WiFi.reconnect();
  }
  bool edge = millis() - phaseStart < 500;
  uint32_t started = millis();
  int ms = probe();
  if (ms < 0 || ms > 300) {
    badUntil = millis() + 1000;
    Serial.printf("[WIFI KHUNG] %s %d ms (loa %s)\n", ms < 0 ? "hong sau" : "cham", ms < 0 ? (int)(millis() - started) : ms, loadOn ? "100%" : "nen");
  }
  (loadOn ? load : quiet).add(ms, edge);
  delay(PROBE_MS);
}
