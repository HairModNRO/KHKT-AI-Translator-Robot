#include <ESP_I2S.h>

const int MIC_SCK = 32, MIC_WS = 25, MIC_SD = 33;
const int SPK_BCLK = 18, SPK_LRC = 19, SPK_DIN = 21;
const int LED_RED = 16, LED_GREEN = 17;

const bool MIC_ON_LEFT = true;

const uint32_t SAMPLE_RATE = 16000;
const int SECONDS = 3;
const size_t TOTAL = SAMPLE_RATE * SECONDS;
const int CHUNK = 256;
const float TARGET_PEAK = 0.40f;
const float MAX_GAIN = 32.0f;

I2SClass mic, spk;
int32_t micChunk[CHUNK * 2];
int16_t spkChunk[CHUNK * 2];
int16_t* block[SECONDS];

inline int16_t& sampleAt(size_t i) { return block[i / SAMPLE_RATE][i % SAMPLE_RATE]; }

int readMicChunk() {
  size_t got = mic.readBytes((char*)micChunk, sizeof(micChunk));
  return got / (2 * sizeof(int32_t));
}

int32_t peak24 = 0;
int spikes = 0;

void record() {

  for (int i = 0; i < 8; i++) readMicChunk();

  digitalWrite(LED_RED, HIGH);
  peak24 = 0;
  spikes = 0;
  int32_t prev = 0;
  size_t n = 0;
  while (n < TOTAL) {
    int frames = readMicChunk();
    for (int i = 0; i < frames && n < TOTAL; i++) {
      int32_t raw = micChunk[i * 2 + (MIC_ON_LEFT ? 0 : 1)];
      int32_t s24 = raw >> 8;
      if (abs(s24) > peak24) peak24 = abs(s24);
      if (n > 0 && abs(s24 - prev) > (1 << 22)) spikes++;
      prev = s24;
      sampleAt(n++) = (int16_t)(raw >> 16);
    }
  }
  digitalWrite(LED_RED, LOW);
}

float normalize() {
  int64_t sum = 0;
  for (size_t i = 0; i < TOTAL; i++) sum += sampleAt(i);
  int32_t mean = sum / (int64_t)TOTAL;
  int32_t peak = 1;
  for (size_t i = 0; i < TOTAL; i++) {
    int32_t v = abs(sampleAt(i) - mean);
    if (v > peak) peak = v;
  }
  float gain = TARGET_PEAK * 32767.0f / peak;
  if (gain > MAX_GAIN) gain = MAX_GAIN;
  for (size_t i = 0; i < TOTAL; i++) {
    int32_t v = (int32_t)((sampleAt(i) - mean) * gain);
    if (v > 32767) v = 32767;
    if (v < -32768) v = -32768;
    sampleAt(i) = (int16_t)v;
  }
  return gain;
}

void play() {
  digitalWrite(LED_GREEN, HIGH);
  size_t pos = 0;
  while (pos < TOTAL) {
    int frames = (TOTAL - pos) > CHUNK ? CHUNK : (TOTAL - pos);
    for (int i = 0; i < frames; i++) {
      int16_t s = sampleAt(pos + i);
      spkChunk[i * 2] = s;
      spkChunk[i * 2 + 1] = s;
    }
    spk.write((uint8_t*)spkChunk, frames * 2 * sizeof(int16_t));
    pos += frames;
  }
  digitalWrite(LED_GREEN, LOW);
}

void setup() {
  Serial.begin(115200);
  delay(1000);
  Serial.println();
  Serial.println("===== T5: THU 3 GIAY -> PHAT LAI (LAP LAI) =====");
  Serial.printf("Ly do khoi dong lai: %d (1 = cap nguon, 9 = sut ap/brownout)\n", (int)esp_reset_reason());

  pinMode(LED_RED, OUTPUT);
  pinMode(LED_GREEN, OUTPUT);

  for (int i = 0; i < SECONDS; i++) {
    block[i] = (int16_t*)malloc(SAMPLE_RATE * sizeof(int16_t));
    if (!block[i]) {
      Serial.printf("LOI: khong du RAM cho khoi %d\n", i);
      while (true) delay(1000);
    }
  }

  mic.setPort(I2S_NUM_0);
  mic.setPins(MIC_SCK, MIC_WS, -1, MIC_SD);
  if (!mic.begin(I2S_MODE_STD, SAMPLE_RATE, I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S mic");
    while (true) delay(1000);
  }
  spk.setPort(I2S_NUM_1);
  spk.setPins(SPK_BCLK, SPK_LRC, SPK_DIN);
  if (!spk.begin(I2S_MODE_STD, SAMPLE_RATE, I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S loa");
    while (true) delay(1000);
  }
  Serial.println("Bat dau: LED do = dang thu, LED xanh = dang phat.");
}

void loop() {
  static int cycle = 0;
  cycle++;
  Serial.printf("[%d] Dang thu %d giay... hay noi vao mic\n", cycle, SECONDS);
  record();
  float gain = normalize();
  Serial.printf("[%d] Dinh: %.1f dBFS, nhay vot: %d -> phat lai (khuech dai x%.1f)\n",
                cycle, 20.0f * log10f((peak24 + 1) / 8388608.0f), spikes, gain);
  play();
}
