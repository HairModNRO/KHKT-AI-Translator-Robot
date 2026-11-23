#include <ESP_I2S.h>

const int MIC_SCK = 32;
const int MIC_WS = 25;
const int MIC_SD = 33;

const uint32_t SAMPLE_RATE = 16000;
const int FRAMES = SAMPLE_RATE / 10;

I2SClass mic;
int32_t buf[FRAMES * 2];
float levelDb(const int32_t* data, int n, int offset, bool* stuck, bool* allZero) {

  int64_t sum = 0;
  int32_t mn = INT32_MAX, mx = INT32_MIN;
  for (int i = 0; i < n; i++) {
    int32_t s = data[i * 2 + offset] >> 8;
    sum += s;
    if (s < mn) mn = s;
    if (s > mx) mx = s;
  }
  *allZero = (mn == 0 && mx == 0);
  *stuck = (mn == mx);
  int32_t mean = sum / n;
  int32_t peak = 1;
  for (int i = 0; i < n; i++) {
    int32_t v = abs((data[i * 2 + offset] >> 8) - mean);
    if (v > peak) peak = v;
  }
  return 20.0f * log10f(peak / 8388608.0f);
}

void setup() {
  Serial.begin(115200);
  delay(1000);
  Serial.println();
  Serial.println("===== T3: MIC INMP441 =====");

  mic.setPort(I2S_NUM_0);
  mic.setPins(MIC_SCK, MIC_WS, -1, MIC_SD);
  if (!mic.begin(I2S_MODE_STD, SAMPLE_RATE, I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S. Bao lai cho nguoi huong dan.");
    while (true) delay(1000);
  }
  Serial.println("I2S da chay. Bat dau in muc am: L = kenh trai, R = kenh phai.");
}

void loop() {
  size_t got = mic.readBytes((char*)buf, sizeof(buf));
  int frames = got / (2 * sizeof(int32_t));
  if (frames < 10) {
    Serial.println("CANH_BAO: khong doc duoc du lieu tu I2S");
    delay(500);
    return;
  }

  bool stuckL, zeroL, stuckR, zeroR;
  float dbL = levelDb(buf, frames, 0, &stuckL, &zeroL);
  float dbR = levelDb(buf, frames, 1, &stuckR, &zeroR);

  Serial.printf("L:%.1f\tR:%.1f\n", dbL, dbR);

  static unsigned long lastWarn = 0;
  if (millis() - lastWarn > 3000 && stuckL && stuckR) {
    lastWarn = millis();
    if (zeroL && zeroR) {
      Serial.println("CANH_BAO: ca 2 kenh toan 0 -> kiem tra day SD (GPIO33), VDD 3V3, GND");
    } else {
      Serial.println("CANH_BAO: so lieu dung yen -> kiem tra day SCK (GPIO32) / WS (GPIO25), co the bi dao");
    }
  }
}
