#include "rv_net.h"
#include <WiFi.h>
#include <WebSocketsClient.h>
#include <esp_wifi.h>

static const uint16_t PHONE_PORT = 14445;
static const uint32_t SWITCH_MS = 10000;

static WebSocketsClient ws;
static NetHandlers h;
static RobotConfig cfg;
static String robotPath, keyHeader, fwVersion;
static size_t spkBuf = 0;
static bool wsUp = false, usePhone = false, refusalLogged = false;
static uint32_t wsDownMs = 0;
static char bootId[9] = "";

static bool jsonStr(const char* j, const char* key, char* out, size_t n) {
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

static int jsonInt(const char* j, const char* key, int def) {
  char pat[24];
  snprintf(pat, sizeof(pat), "\"%s\":", key);
  const char* p = strstr(j, pat);
  return p ? atoi(p + strlen(pat)) : def;
}

static void onText(const uint8_t* payload, size_t len) {
  char msg[512];
  size_t n = len < sizeof(msg) - 1 ? len : sizeof(msg) - 1;
  memcpy(msg, payload, n);
  msg[n] = 0;
  char type[16] = "";
  jsonStr(msg, "type", type, sizeof(type));
  if (!strcmp(type, "config")) {
    h.onConfig(jsonInt(msg, "volume", 100));
  } else if (!strcmp(type, "state")) {
    char state[16] = "idle";
    jsonStr(msg, "state", state, sizeof(state));
    Serial.printf("[STATE] %s\n", state);
    h.onState(state);
  } else if (!strcmp(type, "tts_start")) {
    h.onTtsStart();
  } else if (!strcmp(type, "tts_end")) {
    h.onTtsEnd();
  } else if (!strcmp(type, "error")) {
    char m[32] = "";
    jsonStr(msg, "msg", m, sizeof(m));
    Serial.printf("[LOI SERVER] %s\n", msg);
    h.onError(m);
  } else {
    Serial.printf("[?] %s\n", msg);
  }
}

static void sendHello() {
  if (!bootId[0]) snprintf(bootId, sizeof(bootId), "%08lx", (unsigned long)esp_random());
  char hello[160];
  snprintf(hello, sizeof(hello), "{\"type\":\"hello\",\"fw\":\"%s\",\"codec\":\"ima-adpcm\",\"buf\":%u,\"boot\":\"%s\"}",
           fwVersion.c_str(), (unsigned)spkBuf, bootId);
  ws.sendTXT(hello);
}

static void onWs(WStype_t type, uint8_t* payload, size_t len) {
  switch (type) {
    case WStype_CONNECTED:
      wsUp = true;
      refusalLogged = false;
      Serial.printf("[WS] da noi %s\n", usePhone ? "iPhone" : "VPS");
      sendHello();
      h.onConnected();
      break;
    case WStype_DISCONNECTED:
      if (wsUp) {
        Serial.printf("[WS] mat ket noi %.*s, dang thu lai...\n", (int)len, len ? (const char*)payload : "");
        wsDownMs = millis();
        wsUp = false;
        h.onDisconnected();
      } else if (len && !refusalLogged && strstr((const char*)payload, "HTTP")) {
        refusalLogged = true;
        Serial.printf("[WS] %s tu choi: %.*s\n", usePhone ? "iPhone" : "VPS", (int)len, (const char*)payload);
      }
      break;
    case WStype_TEXT:
      onText(payload, len);
      break;
    case WStype_BIN:
      h.onAudio(payload, len);
      break;
    default:
      break;
  }
}

static void connectServer() {
  String host = usePhone ? WiFi.gatewayIP().toString() : cfg.host;
  uint16_t port = usePhone ? PHONE_PORT : cfg.port;
  ws.disconnect();
  ws.begin(host.c_str(), port, robotPath.c_str());
  ws.setExtraHeaders(keyHeader.c_str());
  ws.onEvent(onWs);
  ws.setReconnectInterval(2000);
  ws.enableHeartbeat(15000, 5000, 2);
  wsDownMs = millis();
  refusalLogged = false;
  Serial.printf("[WS] dang noi %s ws://%s:%d%s\n", usePhone ? "iPhone" : "VPS", host.c_str(), port, robotPath.c_str());
}

static void switchServer() {
  if (wsUp) return;
  if (WiFi.status() != WL_CONNECTED) {
    wsDownMs = millis();
    return;
  }
  if (millis() - wsDownMs < SWITCH_MS) return;
  Serial.printf("[WS] %u s chua noi duoc %s\n", (unsigned)(SWITCH_MS / 1000), usePhone ? "iPhone" : "VPS");
  usePhone = !usePhone;
  connectServer();
}

static void adjustTxPower() {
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

void netBegin(const RobotConfig& config, const char* robotId, const char* robotKey, const char* fw, size_t spkBufBytes,
              const NetHandlers& handlers) {
  cfg = config;
  h = handlers;
  spkBuf = spkBufBytes;
  fwVersion = fw;
  robotPath = String("/ws/robot?id=") + robotId;
  keyHeader = String("X-Robot-Key: ") + robotKey;
  WiFi.mode(WIFI_STA);
  WiFi.setSleep(false);
  esp_wifi_set_protocol(WIFI_IF_STA, WIFI_PROTOCOL_11G | WIFI_PROTOCOL_11N);
  esp_wifi_set_bandwidth(WIFI_IF_STA, WIFI_BW_HT20);
  WiFi.begin(cfg.ssid.c_str(), cfg.pass.c_str());
  WiFi.setTxPower(WIFI_POWER_11dBm);
  Serial.printf("[WIFI] dang noi \"%s\"\n", cfg.ssid.c_str());
  connectServer();
}

void netLoop() {
  static bool wifiWasUp = false;
  bool wifiUp = WiFi.status() == WL_CONNECTED;
  if (wifiUp != wifiWasUp) {
    wifiWasUp = wifiUp;
    if (wifiUp) Serial.printf("[WIFI] da noi, IP %s, song %d dBm\n", WiFi.localIP().toString().c_str(), WiFi.RSSI());
    else Serial.println("[WIFI] mat WiFi");
  }
  ws.loop();
  switchServer();
  adjustTxPower();
}

NetLink netLink() {
  if (WiFi.status() != WL_CONNECTED) return NetLink::NoWifi;
  if (!wsUp) return NetLink::Connecting;
  return usePhone ? NetLink::Phone : NetLink::Vps;
}

bool netWifiUp() { return WiFi.status() == WL_CONNECTED; }
bool netReady() { return wsUp; }
bool netUsingPhone() { return usePhone; }
int netRssi() { return WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : -127; }
void netSendStart() { ws.sendTXT("{\"type\":\"start\"}"); }
void netSendEnd() { ws.sendTXT("{\"type\":\"end\"}"); }
void netSendAudio(const uint8_t* data, size_t len) { ws.sendBIN(data, len); }
