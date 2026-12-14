// T2 - Kiem tra WiFi
// Noi day: giu nguyen LED xanh o GPIO17 tu T1 (khong can noi them).
// Sua WIFI_SSID / WIFI_PASS ben duoi truoc khi nap. ESP32 CHI bat song 2.4GHz.
// Dat khi: ket noi < 10 giay, RSSI > -75 dBm, LED xanh sang dung.

#include <WiFi.h>

const char* WIFI_SSID = "ViKi Pham";
const char* WIFI_PASS = "viki2014";

const int LED_GREEN = 17;

unsigned long lastReport = 0;
bool wasConnected = false;

void connectWiFi() {
  Serial.printf("Dang ket noi '%s' ", WIFI_SSID);
  unsigned long start = millis();
  WiFi.begin(WIFI_SSID, WIFI_PASS);
  while (WiFi.status() != WL_CONNECTED) {
    digitalWrite(LED_GREEN, !digitalRead(LED_GREEN));  // nhay khi dang ket noi
    Serial.print(".");
    delay(250);
    if (millis() - start > 20000) {
      Serial.printf("\nQUA 20 GIAY van chua ket noi (status=%d). Kiem tra ten/mat khau, WiFi 2.4GHz.\n", WiFi.status());
      WiFi.disconnect();
      delay(1000);
      Serial.printf("Thu lai: '%s' ", WIFI_SSID);
      start = millis();
      WiFi.begin(WIFI_SSID, WIFI_PASS);
    }
  }
  digitalWrite(LED_GREEN, HIGH);
  float secs = (millis() - start) / 1000.0;
  Serial.printf("\nDA KET NOI sau %.1f giay -> %s\n", secs, secs < 10 ? "DAT" : "CHAM (van dung duoc)");
  Serial.printf("IP cua ESP32: %s\n", WiFi.localIP().toString().c_str());
}

void setup() {
  Serial.begin(115200);
  delay(1000);
  pinMode(LED_GREEN, OUTPUT);
  Serial.println();
  Serial.println("===== T2: WIFI =====");
  WiFi.mode(WIFI_STA);
  connectWiFi();
  wasConnected = true;
}

void loop() {
  if (WiFi.status() != WL_CONNECTED) {
    if (wasConnected) Serial.println("MAT KET NOI WiFi -> ket noi lai");
    wasConnected = false;
    connectWiFi();
    wasConnected = true;
  }
  if (millis() - lastReport >= 5000) {
    lastReport = millis();
    long rssi = WiFi.RSSI();
    const char* verdict = rssi > -67 ? "TOT" : (rssi > -75 ? "DAT" : "YEU - dua ESP32 lai gan router");
    Serial.printf("RSSI: %ld dBm (%s) | IP: %s\n", rssi, verdict, WiFi.localIP().toString().c_str());
  }
}
