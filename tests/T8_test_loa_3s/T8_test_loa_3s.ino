#include <ESP_I2S.h>
#include <WiFi.h>
#include <WiFiUdp.h>
#include "secrets.h"

const int SPK_BCLK = 18, SPK_LRC = 19, SPK_DIN = 21;
const int LED_RED = 16, LED_GREEN = 17;
const uint32_t FS = 16000;
const float FREQ = 440.0f;
const float LEVEL = 1.0f;
const uint32_t ON_MS = 3000, OFF_MS = 3000;
const bool USE_WIFI = true;

I2SClass spk;
WiFiUDP udp;
uint32_t lastSend = 0;
uint8_t junk[512];
int16_t buf[512];
float phase = 0;
bool on = false;
uint32_t since = 0;
bool started = false;

void setup() {
  Serial.begin(115200);
  delay(300);
  Serial.println("\n===== T8: TEST LOA 3 GIAY KEU / 3 GIAY IM (WiFi bat, gui lien tuc) =====");
  pinMode(LED_RED, OUTPUT);
  pinMode(LED_GREEN, OUTPUT);
  spk.setPins(SPK_BCLK, SPK_LRC, SPK_DIN);
  if (!spk.begin(I2S_MODE_STD, FS, I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S loa");
    while (true) delay(1000);
  }
  if (USE_WIFI) {
    WiFi.mode(WIFI_STA);
    WiFi.setSleep(false);
    WiFi.begin(WIFI_SSID, WIFI_PASS);
    uint32_t t = millis();
    while (WiFi.status() != WL_CONNECTED && millis() - t < 20000) delay(200);
    Serial.printf("[WIFI] %s, song %d dBm
", WiFi.status() == WL_CONNECTED ? "OK" : "CHUA NOI", WiFi.RSSI());
  }
}

void loop() {
  uint32_t now = millis();
  if (!started || now - since >= (on ? ON_MS : OFF_MS)) {
    started = true;
    on = !on;
    since = now;
    digitalWrite(LED_RED, on);
    digitalWrite(LED_GREEN, !on);
    Serial.printf("%s | WiFi %d dBm
", on ? "[LOA] KEU 440 Hz 100% (den do)" : "[LOA] IM (den xanh)", USE_WIFI ? WiFi.RSSI() : 0);
  }
  for (int i = 0; i < 256; i++) {
    int16_t v = on ? (int16_t)(sinf(phase) * 32767.0f * LEVEL) : 0;
    phase += 2.0f * PI * FREQ / FS;
    if (phase > 2.0f * PI) phase -= 2.0f * PI;
    buf[2 * i] = v;
    buf[2 * i + 1] = v;
  }
  spk.write((uint8_t*)buf, sizeof(buf));
  if (USE_WIFI && WiFi.status() == WL_CONNECTED && now - lastSend >= 5) {
    lastSend = now;
    udp.beginPacket(SERVER_HOST, 9);
    udp.write(junk, sizeof(junk));
    udp.endPacket();
  }
}
