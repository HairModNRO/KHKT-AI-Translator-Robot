#include <ESP_I2S.h>

const int SPK_BCLK = 18;
const int SPK_LRC = 19;
const int SPK_DIN = 21;

const uint32_t SAMPLE_RATE = 16000;
const float TONE_HZ = 440.0f;
const float AMPLITUDE = 0.25f;
const int CHUNK = 256;

I2SClass spk;
int16_t out[CHUNK * 2];
float phase = 0;

void writeTone(uint32_t ms, bool on) {
  uint32_t totalFrames = SAMPLE_RATE * ms / 1000;
  const float step = 2.0f * PI * TONE_HZ / SAMPLE_RATE;
  while (totalFrames > 0) {
    int n = totalFrames > CHUNK ? CHUNK : totalFrames;
    for (int i = 0; i < n; i++) {
      int16_t s = 0;
      if (on) {
        s = (int16_t)(sinf(phase) * AMPLITUDE * 32767.0f);
        phase += step;
        if (phase > 2.0f * PI) phase -= 2.0f * PI;
      }
      out[i * 2] = s;
      out[i * 2 + 1] = s;
    }
    spk.write((uint8_t*)out, n * 2 * sizeof(int16_t));
    totalFrames -= n;
  }
}

void setup() {
  Serial.begin(115200);
  delay(1000);
  Serial.println();
  Serial.println("===== T4: LOA MAX98357A =====");
  Serial.printf("Ly do khoi dong lai: %d (1 = cap nguon, 9 = sut ap/brownout)\n", (int)esp_reset_reason());

  spk.setPort(I2S_NUM_1);
  spk.setPins(SPK_BCLK, SPK_LRC, SPK_DIN);
  if (!spk.begin(I2S_MODE_STD, SAMPLE_RATE, I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S. Bao lai cho nguoi huong dan.");
    while (true) delay(1000);
  }
  Serial.println("I2S da chay. Loa se keu 1 giay, nghi 1 giay.");
}

void loop() {
  static int n = 0;
  Serial.printf("Bip %d\n", ++n);
  writeTone(1000, true);
  writeTone(1000, false);
}
