#include <ESP_I2S.h>
#include <esp_system.h>
#include <rv_pins.h>

const uint32_t FS = 16000;
const float GAIN = 8.0f;
const int FRAMES = 256;
const uint32_t K35_PRESS_DELAY_MS = 500, K35_PRESS_MS = 3000;

I2SClass i2s;
int32_t buf[FRAMES * 2];
int32_t peakL = 0, peakR = 0;
uint32_t zeroL = 0, zeroR = 0, total = 0, lastPrintMs = 0;

void k35PowerTask(void*) {
  vTaskDelay(pdMS_TO_TICKS(K35_PRESS_DELAY_MS));
  pinMode(PIN_K35_BTN, OUTPUT);
  digitalWrite(PIN_K35_BTN, LOW);
  Serial.println("[K35] nhan nut bat bo thu");
  vTaskDelay(pdMS_TO_TICKS(K35_PRESS_MS));
  pinMode(PIN_K35_BTN, INPUT);
  Serial.println("[K35] tha nut");
  vTaskDelete(nullptr);
}

float dbfs(int32_t peak) { return peak ? 20.0f * log10f(peak / 8388608.0f) : -180.0f; }

void setup() {
  pinMode(PIN_K35_BTN, INPUT);
  Serial.begin(115200);
  delay(500);
  pinMode(PIN_AMP_SD, OUTPUT);
  digitalWrite(PIN_AMP_SD, HIGH);
  i2s.setPins(PIN_I2S0_BCLK, PIN_I2S0_WS, PIN_AMP_DIN, PIN_ADC_DOUT, PIN_I2S0_MCLK);
  if (!i2s.begin(I2S_MODE_STD, FS, I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("T9 LOI: khong khoi dong duoc I2S0");
    for (;;) delay(1000);
  }
  if (esp_reset_reason() == ESP_RST_POWERON) xTaskCreate(k35PowerTask, "k35", 2048, nullptr, 1, nullptr);
  Serial.printf("T9: mic -> loa truc tiep, %u Hz, he so %.0f, tron 2 kenh\n", (unsigned)FS, GAIN);
}

void loop() {
  size_t got = i2s.readBytes((char*)buf, sizeof(buf));
  int frames = got / (2 * sizeof(int32_t));
  for (int i = 0; i < frames; i++) {
    int32_t l = buf[i * 2] >> 8, r = buf[i * 2 + 1] >> 8;
    peakL = max(peakL, abs(l));
    peakR = max(peakR, abs(r));
    if (l == 0) zeroL++;
    if (r == 0) zeroR++;
    float v = (l + r) * 0.5f * GAIN / 256.0f;
    int32_t s = (int32_t)constrain(v, -32767.0f, 32767.0f) << 16;
    buf[i * 2] = s;
    buf[i * 2 + 1] = s;
  }
  total += frames;
  i2s.write((uint8_t*)buf, got);
  if (millis() - lastPrintMs >= 1000 && total) {
    Serial.printf("T9: trai %.1f dBFS (%u%% so 0) | phai %.1f dBFS (%u%% so 0)\n", dbfs(peakL), (unsigned)(zeroL * 100 / total),
                  dbfs(peakR), (unsigned)(zeroR * 100 / total));
    peakL = peakR = 0;
    zeroL = zeroR = total = 0;
    lastPrintMs = millis();
  }
}
