#include <Arduino.h>

static const char* verdict(bool ok) { return ok ? "DAT" : "LOI"; }

void setup() {
  Serial.begin(115200);
  delay(1500);
  uint32_t flash = ESP.getFlashChipSize(), psram = ESP.getPsramSize();
  Serial.printf("\n=== T0 BOARD ===\nchip %s rev %d, %d nhan\n", ESP.getChipModel(), ESP.getChipRevision(), ESP.getChipCores());
  Serial.printf("flash %u MB, psram %u MB, psram trong %u byte\n", flash >> 20, psram >> 20, ESP.getFreePsram());
  bool chipOk = strstr(ESP.getChipModel(), "S3"), flashOk = flash >= (16u << 20), psramOk = psram >= (7u << 20), memOk = false;
  const size_t words = (1 << 20) / 4;
  uint32_t* p = (uint32_t*)ps_malloc(words * 4);
  if (p) {
    for (size_t i = 0; i < words; i++) p[i] = i * 2654435761u;
    memOk = true;
    for (size_t i = 0; i < words; i++) memOk &= p[i] == i * 2654435761u;
    free(p);
  }
  Serial.printf("chip S3 %s | flash 16 MB %s | psram 8 MB %s | ghi/doc 1 MB PSRAM %s\n", verdict(chipOk), verdict(flashOk),
                verdict(psramOk), verdict(memOk));
  Serial.println(chipOk && flashOk && psramOk && memOk ? "T0 DAT" : "T0 LOI");
}

void loop() {}
