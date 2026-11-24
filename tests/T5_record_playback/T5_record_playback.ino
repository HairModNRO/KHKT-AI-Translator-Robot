#include <WiFi.h>
#include <WebSocketsClient.h>
#include <ESP_I2S.h>
#include <freertos/stream_buffer.h>
#include <esp_wifi.h>
#include "secrets.h"
#include "connected_vi.h"
#include "robot_config.h"
#include "ble_setup.h"

const int MIC_SCK = 32, MIC_WS = 25, MIC_SD = 33;
const int SPK_BCLK = 18, SPK_LRC = 19, SPK_DIN = 21;
const int BTN_A = 26, BTN_B = 27;
const int LED_RED = 16, LED_GREEN = 17;
const char* FW_VERSION = "t5-api-6";

const uint32_t FS = 16000;
const int FRAME = 512;
const int MIC_READ = 256;
const float MIC_GAIN = 1.0f;
const float HPF_HZ = 120.0f;
const uint32_t MAX_REC_MS = 30000;
const int MAX_VOLUME = 100;
const float SPK_CEIL = 1.00f * 32767.0f;
const int FADE = 80;
const size_t MIC_FIFO_BYTES = 32768;
const size_t SPK_FIFO_SIZES[] = {98304, 65536, 32768};
const size_t SPK_HEAP_RESERVE = 110000;
const size_t SPK_PREBUF_BYTES = FS * 300 / 1000 / 2;
const int16_t ADPCM_STEP[89] = {
  7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
  107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
  876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428,
  4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350,
  22385, 24623, 27086, 29794, 32767};
const int8_t ADPCM_IDX[8] = {-1, -1, -1, -1, 2, 4, 6, 8};

I2SClass mic, spk;
WebSocketsClient ws;
int32_t micBuf[MIC_READ * 2];
int16_t sendBuf[FRAME];
int16_t spkBuf[FRAME * 2];

bool wsUp = false, recording = false, needRelease = false;
volatile bool speaking = false, ttsEnded = false, spkPlaying = false;
volatile uint32_t spkUnderruns = 0, spkDropped = 0, spkRxBytes = 0, spkRxLastMs = 0, ttsStartMs = 0;
StreamBufferHandle_t spkFifo;
size_t spkFifoBytes = 0;
uint8_t spkIn[FRAME / 2];
int16_t spkPcm[FRAME];
struct Adpcm {
  int pred = 0, idx = 0;
  void reset() { pred = idx = 0; }
  int16_t decode(uint8_t code) {
    int step = ADPCM_STEP[idx], d = step >> 3;
    if (code & 4) d += step;
    if (code & 2) d += step >> 1;
    if (code & 1) d += step >> 2;
    pred = constrain((code & 8) ? pred - d : pred + d, -32768, 32767);
    idx = constrain(idx + ADPCM_IDX[code & 7], 0, 88);
    return (int16_t)pred;
  }
  uint8_t encode(int16_t x) {
    int step = ADPCM_STEP[idx], diff = x - pred;
    uint8_t code = 0;
    if (diff < 0) { code = 8; diff = -diff; }
    if (diff >= step) { code |= 4; diff -= step; }
    if (diff >= step >> 1) { code |= 2; diff -= step >> 1; }
    if (diff >= step >> 2) code |= 1;
    decode(code);
    return code;
  }
};
Adpcm spkAdpcm, micAdpcm;
int volume = MAX_VOLUME;
char state[16] = "idle";
uint32_t recStart = 0, recSamples = 0, ttsBytes = 0, ttsEndMs = 0;
bool announceDue = false;
uint32_t wsUpMs = 0;
char bootId[9] = "";
RobotConfig cfg;
bool wifiEverUp = false;
const uint16_t PHONE_PORT = 14445;
const uint32_t SWITCH_MS = 10000;
bool usePhone = false;
uint32_t wsDownMs = 0;

struct Biquad {
  float b0, b1, b2, a1, a2, x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  void hp(float fc, float q) {
    const float w = 2.0f * PI * fc / FS, c = cosf(w), al = sinf(w) / (2.0f * q), a0 = 1.0f + al;
    b0 = b2 = (1.0f + c) / 2.0f / a0; b1 = -(1.0f + c) / a0; a1 = -2.0f * c / a0; a2 = (1.0f - al) / a0;
  }
  void reset() { x1 = x2 = y1 = y2 = 0; }
  inline float run(float x) {
    float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x; y2 = y1; y1 = y;
    return y;
  }
};

struct Hpf4 {
  Biquad s1, s2;
  Hpf4(float fc) { s1.hp(fc, 0.5412f); s2.hp(fc, 1.3066f); }
  void reset() { s1.reset(); s2.reset(); }
  inline float run(float x) { return s2.run(s1.run(x)); }
};

struct Limiter {
  static const int LA = 32;
  float buf[LA] = {0}, ceil_, env = 0, g = 1, rel, att;
  int pos = 0;
  Limiter(float ceiling, float releaseMs) : ceil_(ceiling) {
    rel = expf(-1000.0f / (releaseMs * FS));
    att = 1.0f - expf(-4.0f / LA);
  }
  void reset() { memset(buf, 0, sizeof(buf)); pos = 0; env = 0; g = 1; }
  inline float run(float x) {
    float a = fabsf(x);
    env = a > env ? a : env * rel;
    float t = env > ceil_ ? ceil_ / env : 1.0f;
    g += (t - g) * (t < g ? att : 1.0f - rel);
    float y = buf[pos] * g;
    buf[pos] = x;
    if (++pos == LA) pos = 0;
    return y;
  }
};

inline int16_t s16(float v) {
  if (v >= 32767.0f) return 32767;
  if (v <= -32768.0f) return -32768;
  return (int16_t)(v + (v >= 0 ? 0.5f : -0.5f));
}

Hpf4 micHpf(HPF_HZ);
Limiter micLim(0.89f * 32767.0f, 80.0f);
Limiter spkLim(SPK_CEIL, 60.0f);
int fadeIn = FADE;
volatile uint32_t micClip = 0, lastClipMs = 0, micDrop = 0;

inline int16_t micSample(int32_t slot) {
  int32_t raw = slot >> 8;
  if (raw > 8300000 || raw < -8300000) { micClip = micClip + 1; lastClipMs = millis(); }
  float v = micHpf.run(raw * (1.0f / 256.0f)) * MIC_GAIN;
  return s16(micLim.run(v));
}

StreamBufferHandle_t micFifo;
volatile bool capturing = false, capReset = false;

void micTask(void*) {
  uint8_t out[MIC_READ / 2 + 1];
  int half = -1;
  for (;;) {
    size_t got = mic.readBytes((char*)micBuf, sizeof(micBuf));
    if (!capturing) continue;
    if (capReset) { micHpf.reset(); micLim.reset(); micAdpcm.reset(); half = -1; capReset = false; }
    int frames = got / (2 * sizeof(int32_t)), nb = 0;
    for (int i = 0; i < frames; i++) {
      uint8_t code = micAdpcm.encode(micSample(micBuf[i * 2]));
      if (half < 0) half = code;
      else { out[nb++] = half | (code << 4); half = -1; }
    }
    size_t put = xStreamBufferSend(micFifo, out, nb, 0);
    if (put < (size_t)nb) micDrop += (nb - put) * 2;
  }
}

void startRec() {
  int16_t junk[256];
  while (xStreamBufferReceive(micFifo, junk, sizeof(junk), 0) > 0) {}
  micClip = 0;
  micDrop = 0;
  recSamples = 0;
  recStart = millis();
  capReset = true;
  capturing = true;
  recording = true;
  ws.sendTXT("{\"type\":\"start\"}");
  Serial.println("[MIC] bat dau noi...");
}

void pumpMic() {
  while (xStreamBufferBytesAvailable(micFifo) >= FRAME / 2) {
    xStreamBufferReceive(micFifo, sendBuf, FRAME / 2, 0);
    ws.sendBIN((uint8_t*)sendBuf, FRAME / 2);
    recSamples += FRAME;
  }
}

void stopRec() {
  capturing = false;
  pumpMic();
  size_t n = xStreamBufferReceive(micFifo, sendBuf, FRAME / 2, 0);
  if (n) { ws.sendBIN((uint8_t*)sendBuf, n); recSamples += n * 2; }
  recording = false;
  ws.sendTXT("{\"type\":\"end\"}");
  Serial.printf("[MIC] da gui %u ms | mic tran %u mau | rot %u mau\n", recSamples * 1000 / FS, micClip, micDrop);
  if (micClip) Serial.println("[MIC] noi qua gan mic -> lui ra 15-30 cm");
}

void abortRec(const char* why) {
  capturing = false;
  recording = false;
  needRelease = true;
  Serial.printf("[MIC] dung thu: %s - nha nut roi bam lai\n", why);
}

void playPcm(const uint8_t* p, size_t len) {
  size_t samples = len / 2;
  ttsBytes += samples * 2;
  for (size_t off = 0; off < samples; off += FRAME) {
    int n = samples - off > (size_t)FRAME ? FRAME : samples - off;
    for (int i = 0; i < n; i++) {
      int16_t s = (int16_t)(p[(off + i) * 2] | (p[(off + i) * 2 + 1] << 8));
      float v = s * (volume * 0.01f);
      if (fadeIn < FADE) v *= (float)(fadeIn++) / FADE;
      int16_t o = s16(spkLim.run(v));
      spkBuf[i * 2] = o;
      spkBuf[i * 2 + 1] = o;
    }
    spk.write((uint8_t*)spkBuf, n * 2 * sizeof(int16_t));
  }
}

void playConnected() {
  spkLim.reset();
  fadeIn = 0;
  playPcm((const uint8_t*)CONNECTED_PCM, CONNECTED_LEN * 2);
  ttsTail();
  ttsEndMs = millis();
  Serial.printf("[LOA] da phat \"Da ket noi thanh cong\" (%u ms)\n", CONNECTED_LEN * 1000 / FS);
}

void ttsTail() {
  int n = 0;
  float last = 0;
  for (int i = 0; i < Limiter::LA; i++, n++) { last = spkLim.run(0.0f); spkBuf[n * 2] = spkBuf[n * 2 + 1] = s16(last); }
  for (int i = 1; i <= FADE; i++, n++) spkBuf[n * 2] = spkBuf[n * 2 + 1] = s16(last * (1.0f - (float)i / FADE));
  spk.write((uint8_t*)spkBuf, n * 2 * sizeof(int16_t));
}

void spkTask(void*) {
  for (;;) {
    if (!speaking) { vTaskDelay(pdMS_TO_TICKS(5)); continue; }
    if (!spkPlaying) {
      if (!ttsEnded && xStreamBufferBytesAvailable(spkFifo) < SPK_PREBUF_BYTES) { vTaskDelay(pdMS_TO_TICKS(2)); continue; }
      spkPlaying = true;
    }
    size_t n = xStreamBufferReceive(spkFifo, spkIn, sizeof(spkIn), 0);
    if (n) {
      for (size_t i = 0; i < n; i++) {
        spkPcm[2 * i] = spkAdpcm.decode(spkIn[i] & 15);
        spkPcm[2 * i + 1] = spkAdpcm.decode(spkIn[i] >> 4);
      }
      playPcm((const uint8_t*)spkPcm, n * 4);
      continue;
    }
    if (ttsEnded) {
      ttsTail();
      spkPlaying = false;
      ttsEndMs = millis();
      speaking = false;
      Serial.printf("[LOA] phat xong %u ms am thanh dich | hut tieng %u lan, rot %u byte | nhan %u byte, goi cuoi sau %u ms\n",
                    ttsBytes / 2 * 1000 / FS, spkUnderruns, spkDropped, spkRxBytes, spkRxLastMs - ttsStartMs);
      continue;
    }
    Serial.printf("[LOA] hut tieng: da phat %u ms, %u ms sau tts_start, da nhan %u byte\n",
                  ttsBytes / 2 * 1000 / FS, millis() - ttsStartMs, spkRxBytes);
    spkUnderruns = spkUnderruns + 1;
    spkPlaying = false;
  }
}

bool jsonStr(const char* j, const char* key, char* out, size_t n) {
  char pat[24];
  snprintf(pat, sizeof(pat), "\"%s\":\"", key);
  const char* p = strstr(j, pat);
  if (!p) return false;
  p += strlen(pat);
  size_t i = 0;
  while (*p && *p != '"' && i + 1 < n) out[i++] = *p++;
  out[i] = 0;
  return true;
}

int jsonInt(const char* j, const char* key, int def) {
  char pat[24];
  snprintf(pat, sizeof(pat), "\"%s\":", key);
  const char* p = strstr(j, pat);
  return p ? atoi(p + strlen(pat)) : def;
}

void onText(const uint8_t* payload, size_t len) {
  char msg[256];
  size_t n = len < sizeof(msg) - 1 ? len : sizeof(msg) - 1;
  memcpy(msg, payload, n);
  msg[n] = 0;
  char type[16] = "";
  jsonStr(msg, "type", type, sizeof(type));
  if (!strcmp(type, "config")) {
    volume = constrain(jsonInt(msg, "volume", MAX_VOLUME), 0, MAX_VOLUME);
    char dir[8] = "?";
    jsonStr(msg, "dir", dir, sizeof(dir));
    Serial.printf("[CONFIG] am luong %d%%, chieu dich %s\n", volume, dir);
  } else if (!strcmp(type, "state")) {
    jsonStr(msg, "state", state, sizeof(state));
    Serial.printf("[STATE] %s\n", state);
    if (!strcmp(state, "idle") && speaking) ttsEnded = true;
    if (recording && !strcmp(state, "translating")) abortRec("server tu ket thuc cau (qua 30 s)");
  } else if (!strcmp(type, "tts_start")) {
    xStreamBufferReset(spkFifo);
    spkAdpcm.reset();
    spkLim.reset();
    fadeIn = 0;
    ttsBytes = 0;
    spkUnderruns = spkDropped = spkRxBytes = 0;
    ttsStartMs = spkRxLastMs = millis();
    ttsEnded = spkPlaying = false;
    speaking = true;
  } else if (!strcmp(type, "tts_end")) {
    if (speaking) ttsEnded = true;
  } else if (!strcmp(type, "error")) {
    char m[24] = "";
    jsonStr(msg, "msg", m, sizeof(m));
    if (!strcmp(m, "no_speech")) Serial.println("[SERVER] khong nghe thay tieng noi (bam nham / qua nho)");
    else Serial.printf("[LOI SERVER] %s\n", msg);
    if (recording && !strcmp(m, "busy")) abortRec("server dang ban");
  } else {
    Serial.printf("[?] %s\n", msg);
  }
}

void onWs(WStype_t type, uint8_t* payload, size_t len) {
  switch (type) {
    case WStype_CONNECTED:
      wsUp = true;
      wsUpMs = millis();
      announceDue = true;
      Serial.printf("[WS] da noi %s\n", usePhone ? "iPhone" : "VPS");
      {
        if (!bootId[0]) snprintf(bootId, sizeof(bootId), "%08lx", (unsigned long)esp_random());
        char hello[128];
        snprintf(hello, sizeof(hello),
                 "{\"type\":\"hello\",\"fw\":\"%s\",\"codec\":\"ima-adpcm\",\"buf\":%u,\"boot\":\"%s\"}",
                 FW_VERSION, (unsigned)spkFifoBytes, bootId);
        ws.sendTXT(hello);
        Serial.printf("[WS] boot %s\n", bootId);
      }
      break;
    case WStype_DISCONNECTED:
      if (wsUp) {
        Serial.println("[WS] mat ket noi, dang thu lai...");
        wsDownMs = millis();
      }
      if (recording) needRelease = true;
      wsUp = recording = speaking = false;
      capturing = false;
      strcpy(state, "idle");
      break;
    case WStype_TEXT:
      onText(payload, len);
      break;
    case WStype_BIN:
      if (speaking && !ttsEnded) {
        size_t sent = xStreamBufferSend(spkFifo, payload, len, 0);
        if (sent < len) spkDropped = spkDropped + (len - sent);
        spkRxBytes = spkRxBytes + len;
        spkRxLastMs = millis();
      }
      break;
    default:
      break;
  }
}

void connectServer() {
  String host = usePhone ? WiFi.gatewayIP().toString() : cfg.host;
  uint16_t port = usePhone ? PHONE_PORT : cfg.port;
  String path = String("/ws/robot?id=") + ROBOT_ID;
  ws.disconnect();
  ws.begin(host.c_str(), port, path.c_str());
  ws.setExtraHeaders("X-Robot-Key: " ROBOT_KEY);
  ws.onEvent(onWs);
  ws.setReconnectInterval(2000);
  ws.enableHeartbeat(15000, 5000, 2);
  wsDownMs = millis();
  Serial.printf("[WS] dang noi %s ws://%s:%d%s\n", usePhone ? "iPhone" : "VPS", host.c_str(), port, path.c_str());
}

void switchServer() {
  if (wsUp) return;
  if (WiFi.status() != WL_CONNECTED) { wsDownMs = millis(); return; }
  if (millis() - wsDownMs < SWITCH_MS) return;
  usePhone = !usePhone;
  connectServer();
}

bool buttonPressed() {
  static bool stable = false, last = false;
  static uint32_t t = 0;
  bool raw = digitalRead(BTN_A) == LOW || digitalRead(BTN_B) == LOW;
  if (raw != last) { last = raw; t = millis(); }
  if (millis() - t > 30) stable = raw;
  return stable;
}

void adjustTxPower() {
  static uint32_t last = 0;
  static wifi_power_t current = WIFI_POWER_11dBm;
  if (millis() - last < 5000 || WiFi.status() != WL_CONNECTED) return;
  last = millis();
  int rssi = WiFi.RSSI();
  wifi_power_t want = rssi >= -65 ? WIFI_POWER_5dBm
                    : rssi >= -70 ? WIFI_POWER_8_5dBm
                    : rssi >= -75 ? WIFI_POWER_11dBm
                    : WIFI_POWER_15dBm;
  if (want == current) return;
  current = want;
  WiFi.setTxPower(want);
  Serial.printf("[WIFI] song %d dBm -> cong suat phat %.1f dBm\n", rssi, want / 4.0f);
}

bool canStart() { return wsUp && !speaking && !strcmp(state, "idle") && millis() - ttsEndMs > 120; }

void updateLeds() {
  uint32_t ms = millis();
  if (!wsUp) {
    bool on = (ms / 250) % 2;
    digitalWrite(LED_RED, on);
    digitalWrite(LED_GREEN, on);
    return;
  }
  bool clipFlash = recording && ms - lastClipMs < 300 && (ms / 50) % 2;
  digitalWrite(LED_RED, recording && !clipFlash);
  bool translating = !strcmp(state, "translating");
  bool ready = canStart() && (!usePhone || (ms / 1000) % 2);
  bool green = recording ? false : translating ? (ms / 100) % 2 : (speaking || ready);
  digitalWrite(LED_GREEN, green);
}

bool heldAtBoot() {
  if (digitalRead(BTN_A) == HIGH && digitalRead(BTN_B) == HIGH) return false;
  Serial.println("[NUT] dang giu nut luc bat - giu 3 giay de vao che do cai WiFi");
  uint32_t t = millis();
  while (millis() - t < 3000) {
    if (digitalRead(BTN_A) == HIGH && digitalRead(BTN_B) == HIGH) return false;
    digitalWrite(LED_RED, (millis() / 100) % 2);
    delay(10);
  }
  return true;
}

void checkWifiSetup() {
  if (wifiEverUp) return;
  if (WiFi.status() == WL_CONNECTED) {
    wifiEverUp = true;
    return;
  }
  if (millis() < 30000) return;
  Serial.println("[WIFI] 30 giay chua vao duoc WiFi -> khoi dong lai vao che do cai WiFi qua Bluetooth");
  setSetupFlag();
  delay(100);
  ESP.restart();
}

void setup() {
  Serial.begin(115200);
  delay(500);
  Serial.println("\n===== T5: ROBOT PHIEN DICH - BAN API (server trung gian) =====");
  pinMode(BTN_A, INPUT_PULLUP);
  pinMode(BTN_B, INPUT_PULLUP);
  pinMode(LED_RED, OUTPUT);
  pinMode(LED_GREEN, OUTPUT);
  RobotConfig defaults;
  defaults.ssid = WIFI_SSID;
  defaults.pass = WIFI_PASS;
  defaults.host = SERVER_HOST;
  defaults.port = SERVER_PORT;
  cfg = loadConfig(defaults);
  bool flagged = takeSetupFlag();
  if (flagged || heldAtBoot()) {
    for (int pin : {SPK_BCLK, SPK_LRC, SPK_DIN}) {
      pinMode(pin, OUTPUT);
      digitalWrite(pin, LOW);
    }
    runBleSetup(cfg, ROBOT_ID, FW_VERSION, LED_RED, LED_GREEN);
  }
  btMemRelease(BT_MODE_BTDM);

  mic.setPort(I2S_NUM_0);
  mic.setPins(MIC_SCK, MIC_WS, -1, MIC_SD);
  if (!mic.begin(I2S_MODE_STD, FS, I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S mic");
    while (true) delay(1000);
  }
  spk.setPort(I2S_NUM_1);
  spk.setPins(SPK_BCLK, SPK_LRC, SPK_DIN);
  if (!spk.begin(I2S_MODE_STD, FS, I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S loa");
    while (true) delay(1000);
  }
  micFifo = xStreamBufferCreate(MIC_FIFO_BYTES, 1);
  xTaskCreatePinnedToCore(micTask, "mic", 4096, nullptr, 5, nullptr, 1);
  size_t heapBeforeSpk = ESP.getFreeHeap();
  for (size_t i = 0; i < 3; i++) {
    size_t s = SPK_FIFO_SIZES[i];
    if (i < 2 && heapBeforeSpk < s + SPK_HEAP_RESERVE) continue;
    spkFifo = xStreamBufferCreate(s, 1);
    if (spkFifo) { spkFifoBytes = s; break; }
  }
  if (!spkFifo) {
    Serial.println("LOI: khong du RAM cho dem loa");
    while (true) delay(1000);
  }
  Serial.printf("[LOA] dem phat %u byte (~%u ms), RAM truoc do %u\n", (unsigned)spkFifoBytes, (unsigned)(spkFifoBytes * 2000 / FS), (unsigned)heapBeforeSpk);
  xTaskCreatePinnedToCore(spkTask, "spk", 4096, nullptr, 4, nullptr, 1);

  btStop();
  WiFi.mode(WIFI_STA);
  WiFi.setSleep(false);
  esp_wifi_set_protocol(WIFI_IF_STA, WIFI_PROTOCOL_11G | WIFI_PROTOCOL_11N);
  esp_wifi_set_bandwidth(WIFI_IF_STA, WIFI_BW_HT20);
  WiFi.begin(cfg.ssid.c_str(), cfg.pass.c_str());
  WiFi.setTxPower(WIFI_POWER_11dBm);
  Serial.printf("[WIFI] dang noi \"%s\"", cfg.ssid.c_str());
  uint32_t t = millis();
  while (WiFi.status() != WL_CONNECTED && millis() - t < 20000) {
    delay(250);
    Serial.print('.');
    digitalWrite(LED_RED, !digitalRead(LED_RED));
  }
  if (WiFi.status() == WL_CONNECTED)
    Serial.printf("\n[WIFI] OK, IP %s, song %d dBm\n", WiFi.localIP().toString().c_str(), WiFi.RSSI());
  else
    Serial.println("\n[WIFI] CHUA NOI DUOC - van chay, se tu thu lai");
  Serial.printf("[RAM] con trong %u byte\n", ESP.getFreeHeap());

  connectServer();
}

void loop() {
  bool pressed = buttonPressed();
  if (!pressed) needRelease = false;
  if (pressed && !needRelease && !recording) {
    if (canStart()) startRec();
    else needRelease = true;
  }
  if (recording) {
    pumpMic();
    if (!pressed || millis() - recStart > MAX_REC_MS) {
      stopRec();
      needRelease = pressed;
    }
  }
  ws.loop();
  switchServer();
  if (announceDue && wsUp && !recording && !speaking && millis() - wsUpMs > 1000) {
    announceDue = false;
    playConnected();
  }
  checkWifiSetup();
  updateLeds();
  adjustTxPower();
  delay(1);
}
