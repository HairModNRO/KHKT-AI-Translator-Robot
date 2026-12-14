#include "rv_audio.h"
#include <ESP_I2S.h>
#include <esp_heap_caps.h>
#include <freertos/stream_buffer.h>
#include "rv_dsp.h"
#include "rv_pins.h"

#ifndef RV_I2S0_MCLK
#define RV_I2S0_MCLK PIN_I2S0_MCLK
#endif

static const int FRAME = 512;
static const int MIC_READ = 256;
static const float HPF_HZ = 120.0f;
static const size_t MIC_FIFO_BYTES = 65536;
static const size_t SPK_PREBUF_BYTES = DSP_FS * 300 / 1000 / 2;
static const int FADE = 80;
static const uint32_t AMP_OFF_DELAY_MS = 200;
static const uint32_t STARVE_GIVEUP_MS = 3000;
static const int32_t CLIP_RAW = 8300000;

static I2SClass i2s0, i2s1;
static StreamBufferHandle_t micFifo, spkFifo;
static StaticStreamBuffer_t spkFifoStruct;
static size_t spkFifoBytes = 0;

static volatile MicSource micSource = MicSource::Builtin;
static float micGain[2] = {BUILTIN_GAIN, K35_GAIN};
static uint8_t micSlot[2] = {0, 0};
static volatile bool capturing = false, capReset = false;
static volatile float levelDb = -90;
static volatile uint32_t lastClipMs = 0, clipCount = 0, dropCount = 0;
static Hpf4 micHpf(HPF_HZ);
static Limiter micLim(0.89f * 32767.0f, 80.0f);
static Adpcm micAdpcm;

static volatile int volume = 100;
static volatile bool speaking = false, ttsEnded = false, spkPlaying = false, ampOn = false;
static volatile uint32_t speakEndMs = 0, ampOffAt = 0, playGen = 0, lastDataMs = 0;
static Limiter spkLim(32767.0f, 60.0f);
static Adpcm spkAdpcm;
static int fadeIn = FADE;
static int32_t spkOut[FRAME * 2];

static void ampEnable(bool on) {
  digitalWrite(PIN_AMP_SD, on ? HIGH : LOW);
  ampOn = on;
}

static void micTask(void*) {
  static int32_t buf[MIC_READ * 2];
  uint8_t out[MIC_READ / 2 + 1];
  int half = -1;
  for (;;) {
    I2SClass& src = micSource == MicSource::Wireless ? i2s0 : i2s1;
    size_t got = src.readBytes((char*)buf, sizeof(buf));
    if (!capturing) continue;
    if (capReset) {
      micHpf.reset();
      micLim.reset();
      micAdpcm.reset();
      half = -1;
      capReset = false;
    }
    float gain = micGain[(int)micSource];
    int slot = micSlot[(int)micSource];
    int frames = got / (2 * sizeof(int32_t)), nb = 0;
    float energy = 0;
    for (int i = 0; i < frames; i++) {
      int32_t raw = buf[i * 2 + slot] >> 8;
      if (raw > CLIP_RAW || raw < -CLIP_RAW) {
        clipCount = clipCount + 1;
        lastClipMs = millis();
      }
      int16_t s = s16(micLim.run(micHpf.run(raw * (1.0f / 256.0f)) * gain));
      energy += (float)s * s;
      uint8_t code = micAdpcm.encode(s);
      if (half < 0) half = code;
      else {
        out[nb++] = half | (code << 4);
        half = -1;
      }
    }
    if (frames) levelDb = 10.0f * log10f(energy / frames / (32768.0f * 32768.0f) + 1e-9f);
    size_t put = xStreamBufferSend(micFifo, out, nb, 0);
    if (put < (size_t)nb) dropCount = dropCount + (nb - put) * 2;
  }
}

static void playPcm(const int16_t* p, size_t samples) {
  for (size_t off = 0; off < samples; off += FRAME) {
    int n = samples - off > (size_t)FRAME ? FRAME : samples - off;
    for (int i = 0; i < n; i++) {
      float v = p[off + i] * (volume * 0.01f);
      if (fadeIn < FADE) v *= (float)(fadeIn++) / FADE;
      int32_t o = (int32_t)s16(spkLim.run(v)) << 16;
      spkOut[i * 2] = o;
      spkOut[i * 2 + 1] = o;
    }
    i2s0.write((uint8_t*)spkOut, n * 2 * sizeof(int32_t));
  }
}

static void playTail() {
  int n = 0;
  float last = 0;
  for (int i = 0; i < Limiter::LA; i++, n++) {
    last = spkLim.run(0.0f);
    spkOut[n * 2] = spkOut[n * 2 + 1] = (int32_t)s16(last) << 16;
  }
  for (int i = 1; i <= FADE; i++, n++) spkOut[n * 2] = spkOut[n * 2 + 1] = (int32_t)s16(last * (1.0f - (float)i / FADE)) << 16;
  i2s0.write((uint8_t*)spkOut, n * 2 * sizeof(int32_t));
}

static void beginOutput() {
  ampOffAt = UINT32_MAX;
  spkLim.reset();
  fadeIn = 0;
  ampEnable(true);
}

static void markOutputEnd() {
  speakEndMs = millis();
  ampOffAt = speakEndMs + AMP_OFF_DELAY_MS;
}

static bool starved() { return millis() - lastDataMs > STARVE_GIVEUP_MS; }

static void spkTask(void*) {
  static uint8_t in[FRAME / 2];
  static int16_t pcm[FRAME];
  for (;;) {
    if (!speaking) {
      if (ampOn && millis() >= ampOffAt) ampEnable(false);
      vTaskDelay(pdMS_TO_TICKS(5));
      continue;
    }
    uint32_t gen = playGen;
    if (!spkPlaying) {
      if (!ttsEnded && !starved() && xStreamBufferBytesAvailable(spkFifo) < SPK_PREBUF_BYTES) {
        vTaskDelay(pdMS_TO_TICKS(2));
        continue;
      }
      spkPlaying = true;
    }
    size_t n = xStreamBufferReceive(spkFifo, in, sizeof(in), 0);
    if (n) {
      lastDataMs = millis();
      for (size_t i = 0; i < n; i++) {
        pcm[2 * i] = spkAdpcm.decode(in[i] & 15);
        pcm[2 * i + 1] = spkAdpcm.decode(in[i] >> 4);
      }
      playPcm(pcm, n * 2);
      continue;
    }
    if (ttsEnded || starved()) {
      playTail();
      if (gen == playGen) {
        markOutputEnd();
        spkPlaying = false;
        speaking = false;
        Serial.println(ttsEnded ? "[LOA] phat xong" : "[LOA] 3 giay khong co du lieu, dung phat");
      }
      continue;
    }
    Serial.println("[LOA] hut tieng, dem lai");
    spkPlaying = false;
  }
}

static bool fail(const char* step) {
  Serial.printf("[AUDIO] LOI: %s\n", step);
  return false;
}

bool audioBegin(size_t bytes) {
  pinMode(PIN_AMP_SD, OUTPUT);
  ampEnable(false);
  i2s0.setPort(I2S_NUM_0);
  i2s0.setPins(PIN_I2S0_BCLK, PIN_I2S0_WS, PIN_AMP_DIN, PIN_ADC_DOUT, RV_I2S0_MCLK);
  if (!i2s0.begin(I2S_MODE_STD, DSP_FS, I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO)) return fail("I2S0 (loa + PCM1808)");
  i2s1.setPort(I2S_NUM_1);
  i2s1.setPins(PIN_MIC_SCK, PIN_MIC_WS, -1, PIN_MIC_SD);
  if (!i2s1.begin(I2S_MODE_STD, DSP_FS, I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO)) return fail("I2S1 (mic may)");
  micFifo = xStreamBufferCreate(MIC_FIFO_BYTES, 1);
  if (!micFifo) return fail("FIFO mic");
  size_t storageBytes = bytes + 1;
  uint8_t* storage = (uint8_t*)heap_caps_malloc(storageBytes, MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT);
  if (!storage) return fail("PSRAM cho FIFO loa");
  spkFifo = xStreamBufferCreateStatic(storageBytes, 1, storage, &spkFifoStruct);
  spkFifoBytes = bytes;
  xTaskCreatePinnedToCore(micTask, "mic", 4096, nullptr, 5, nullptr, 1);
  xTaskCreatePinnedToCore(spkTask, "spk", 4096, nullptr, 4, nullptr, 1);
  return true;
}

size_t audioSpkFifoBytes() { return spkFifoBytes; }

void audioSetMic(MicSource s) {
  micSource = s;
  capReset = true;
}

MicSource audioMic() { return micSource; }
void audioSetMicGain(MicSource s, float gain) { micGain[(int)s] = gain; }
void audioSetMicSlot(MicSource s, uint8_t slot) {
  micSlot[(int)s] = slot & 1;
  capReset = true;
}

void audioCaptureStart() {
  capturing = false;
  xStreamBufferReset(micFifo);
  levelDb = -90;
  clipCount = 0;
  dropCount = 0;
  capReset = true;
  capturing = true;
}

void audioCaptureStop() { capturing = false; }
size_t audioAdpcmAvailable() { return xStreamBufferBytesAvailable(micFifo); }
size_t audioReadAdpcm(uint8_t* dst, size_t max) { return xStreamBufferReceive(micFifo, dst, max, 0); }
float audioLevelDb() { return levelDb; }
uint32_t audioLastClipMs() { return lastClipMs; }
uint32_t audioClipCount() { return clipCount; }
uint32_t audioDropCount() { return dropCount; }

void audioSetVolume(int pct) { volume = constrain(pct, 0, 100); }

void audioPlayStart() {
  playGen = playGen + 1;
  xStreamBufferReset(spkFifo);
  spkAdpcm.reset();
  ttsEnded = false;
  spkPlaying = false;
  lastDataMs = millis();
  beginOutput();
  speaking = true;
}

void audioPlayPush(const uint8_t* adpcm, size_t len) {
  if (speaking && !ttsEnded) xStreamBufferSend(spkFifo, adpcm, len, 0);
}

void audioPlayEnd() {
  if (speaking) ttsEnded = true;
}

bool audioSpeaking() { return speaking; }
uint32_t audioSpeakEndMs() { return speakEndMs; }

void audioPlayPcmBlocking(const int16_t* pcm, size_t samples) {
  beginOutput();
  playPcm(pcm, samples);
  playTail();
  markOutputEnd();
}
