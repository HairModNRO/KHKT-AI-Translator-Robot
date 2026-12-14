#include <Preferences.h>
#include <ble_setup.h>
#include <connected_vi.h>
#include <robot_config.h>
#include <rv_audio.h>
#include <rv_battery.h>
#include <rv_display.h>
#include <rv_dsp.h>
#include <rv_net.h>
#include <rv_pins.h>
#include <rv_testkit.h>
#include <rv_touch.h>
#include "secrets.h"

const char* FW_VERSION = "v2-s3-1";
const size_t SPK_FIFO_BYTES = 512 * 1024;
const size_t SEND_CHUNK = 256;
const uint32_t ANNOUNCE_DELAY_MS = 1000, WIFI_SETUP_AFTER_MS = 30000, STATUS_EVERY_MS = 1000, CLIP_TOAST_GAP_MS = 2000,
               SPEAKER_TAIL_MS = 200, CLIP_RECENT_MS = 300, RESTART_DELAY_MS = 300, HEALTH_LOG_EVERY_MS = 60000;
const uint32_t K35_PRESS_DELAY_MS = 500, K35_PRESS_MS = 3000;
const int RSSI_NONE = -127;
const bool HAS_BUILTIN_MIC = false;

RobotConfig cfg;
char serverState[16] = "idle", rejectWhy[64] = "";
bool armed = false, recording = false, announceDue = false, wifiEverUp = false;
uint32_t recStart = 0, wsUpMs = 0, lastStatus = 0, lastClipToast = 0, lastHealthLog = 0, sentBytes = 0;
float peakDb = -90;
uint8_t sendBuf[SEND_CHUNK];

const char* micName() { return audioMic() == MicSource::Wireless ? "cai ao" : "may"; }

bool canStart() {
  return netReady() && !audioSpeaking() && !strcmp(serverState, "idle") && millis() - audioSpeakEndMs() > SPEAKER_TAIL_MS;
}

void sendPendingAudio(size_t minChunk) {
  while (audioAdpcmAvailable() >= minChunk) {
    size_t n = audioReadAdpcm(sendBuf, SEND_CHUNK);
    if (!n) break;
    netSendAudio(sendBuf, n);
    sentBytes += n;
  }
}

void stopRec() {
  audioCaptureStop();
  sendPendingAudio(1);
  netSendEnd();
  recording = armed = false;
  Serial.printf("[MIC] da gui %u ms (mic %s) | dinh %.0f dBFS | tran %u | rot %u\n", (unsigned)(sentBytes * 2000 / DSP_FS),
                micName(), peakDb, (unsigned)audioClipCount(), (unsigned)audioDropCount());
}

void abortRec(const char* why) {
  audioCaptureStop();
  recording = armed = false;
  strlcpy(rejectWhy, why, sizeof(rejectWhy));
  Serial.printf("[MIC] dung: %s\n", why);
}

void saveMic(MicSource m) {
  Preferences p;
  p.begin("robot", false);
  p.putUChar("mic", (uint8_t)m);
  p.end();
}

MicSource loadMic() {
  if (!HAS_BUILTIN_MIC) return MicSource::Wireless;
  Preferences p;
  p.begin("robot", true);
  uint8_t m = p.getUChar("mic", 0);
  p.end();
  return m ? MicSource::Wireless : MicSource::Builtin;
}

void showNow(Screen s, const char* text) {
  displaySetScreen(s, text);
  displayLoop();
}

void showStatus(int rssi, const char* link) {
  displaySetStatus({rssi, link, audioMic() == MicSource::Wireless, batteryPresent() ? batteryPercent() : -1, batteryLow()});
}

void enterWifiSetup(const char* why) {
  Serial.printf("[WIFI] vao cai WiFi: %s\n", why);
  setSetupFlag();
  showNow(Screen::BleSetup, "Đang khởi động lại…");
  delay(RESTART_DELAY_MS);
  ESP.restart();
}

void onTouch(TouchEvent e) {
  switch (e) {
    case TouchEvent::Down:
      announceDue = false;
      armed = canStart();
      if (armed) {
        sentBytes = 0;
        peakDb = -90;
        audioCaptureStart();
      } else {
        snprintf(rejectWhy, sizeof(rejectWhy), "ws %d, loa %d, server %s, loa dung %u ms", netReady(), audioSpeaking(),
                 serverState, (unsigned)(millis() - audioSpeakEndMs()));
      }
      break;
    case TouchEvent::TalkStart:
      if (armed) netSendStart();
      if (!armed) {
        Serial.printf("[MIC] chua nhan (luc cham: %s)\n", rejectWhy);
        displayToast(netReady() ? "Chưa sẵn sàng, chờ chút" : "Chưa kết nối server");
        break;
      }
      recording = true;
      recStart = millis();
      Serial.printf("[MIC] bat dau noi (mic %s)\n", micName());
      break;
    case TouchEvent::TalkEnd:
      if (recording) stopRec();
      armed = false;
      break;
    case TouchEvent::Cancel:
      if (armed && !recording) audioCaptureStop();
      armed = false;
      break;
    case TouchEvent::Hint:
      displayToast("Giữ nút để nói");
      break;
    case TouchEvent::SwitchMic: {
      if (!HAS_BUILTIN_MIC) {
        displayToast("Chỉ có mic cài áo");
        break;
      }
      MicSource m = audioMic() == MicSource::Builtin ? MicSource::Wireless : MicSource::Builtin;
      audioSetMic(m);
      saveMic(m);
      lastStatus = 0;
      Serial.printf("[MIC] chuyen sang mic %s\n", micName());
      displayToast(m == MicSource::Wireless ? "Đã chuyển: Mic cài áo" : "Đã chuyển: Mic máy");
      break;
    }
    case TouchEvent::WifiSetup:
      enterWifiSetup("cham 5 lan");
      break;
    default:
      break;
  }
}

void onConfig(int volume) {
  audioSetVolume(volume);
  Serial.printf("[CONFIG] am luong %d%%\n", volume);
}

void onState(const char* s) {
  strlcpy(serverState, s, sizeof(serverState));
  if (!strcmp(s, "idle") && audioSpeaking()) audioPlayEnd();
  if (recording && !strcmp(s, "translating")) abortRec("server tu ket thuc cau");
}

void onError(const char* msg) {
  if (!strcmp(msg, "no_speech")) {
    displayToast("Không nghe rõ, nói lại");
  } else if (!strcmp(msg, "busy")) {
    displayToast("Server đang bận");
    if (recording) abortRec("server dang ban");
  } else {
    displayToast("Lỗi dịch, thử lại");
  }
}

void onConnected() {
  announceDue = true;
  wsUpMs = millis();
}

void onDisconnected() {
  if (recording || armed) abortRec("mat ket noi");
  audioPlayEnd();
  strcpy(serverState, "idle");
}

void onBleStatus(const char* s) {
  const char* text = !strcmp(s, "waiting")    ? "Mở app, chọn Cài WiFi"
                     : !strcmp(s, "scanning") ? "Đang quét WiFi…"
                     : !strcmp(s, "testing")  ? "Đang thử WiFi…"
                     : !strcmp(s, "ok")       ? "Đã lưu, đang khởi động lại"
                                              : "WiFi lỗi, thử lại";
  showNow(Screen::BleSetup, text);
}

void updateScreen() {
  if (!netWifiUp()) displaySetScreen(Screen::WifiJoin, cfg.ssid.c_str());
  else if (!netReady()) displaySetScreen(Screen::Reconnect, netUsingPhone() ? "iPhone" : "VPS");
  else if (recording) displaySetScreen(Screen::Listening);
  else if (audioSpeaking() || !strcmp(serverState, "speaking")) displaySetScreen(Screen::Speaking);
  else if (strcmp(serverState, "idle")) displaySetScreen(Screen::Translating);
  else displaySetScreen(Screen::Ready, "Giữ nút để nói");
  if (recording) {
    displaySetLevel(audioLevelDb(), millis() - recStart);
    if (millis() - audioLastClipMs() < CLIP_RECENT_MS && millis() - lastClipToast > CLIP_TOAST_GAP_MS) {
      lastClipToast = millis();
      displayToast("Nói xa mic ra");
    }
  }
  if (millis() - lastStatus >= STATUS_EVERY_MS) {
    lastStatus = millis();
    NetLink l = netLink();
    showStatus(netRssi(), l == NetLink::Vps ? "VPS" : l == NetLink::Phone ? "iPhone" : "--");
  }
}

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

void k35PowerOn() {
  if (esp_reset_reason() != ESP_RST_POWERON) {
    Serial.println("[K35] khoi dong lai mem, bo thu van dang bat, khong nhan nut");
    return;
  }
  xTaskCreate(k35PowerTask, "k35", 2048, nullptr, 1, nullptr);
}

void setup() {
  pinMode(PIN_K35_BTN, INPUT);
  pinMode(PIN_AMP_SD, OUTPUT);
  digitalWrite(PIN_AMP_SD, LOW);
  Serial.begin(115200);
  delay(300);
  Serial.printf("\n===== ROBOT PHIEN DICH V2 (%s) | reset %d =====\n", FW_VERSION, (int)esp_reset_reason());
  k35PowerOn();
  displayBegin();
  showNow(Screen::Boot, nullptr);
  touchBegin(PIN_TOUCH);
  batteryBegin(PIN_VBAT);
  audioSetMic(loadMic());
  Serial.printf("[MIC] mic %s\n", micName());
  RobotConfig defaults;
  defaults.ssid = WIFI_SSID;
  defaults.pass = WIFI_PASS;
  defaults.host = SERVER_HOST;
  defaults.port = SERVER_PORT;
  cfg = loadConfig(defaults);
  if (takeSetupFlag()) {
    String bleName = bleDeviceName(ROBOT_ID);
    showStatus(RSSI_NONE, bleName.c_str());
    runBleSetup(cfg, ROBOT_ID, FW_VERSION, onBleStatus);
  }
  if (!audioBegin(SPK_FIFO_BYTES)) {
    showNow(Screen::Boot, "Lỗi âm thanh – xem Serial");
    testHalt("LOI: khong khoi dong duoc am thanh (xem dong [AUDIO] o tren)");
  }
  netBegin(cfg, ROBOT_ID, ROBOT_KEY, FW_VERSION, audioSpkFifoBytes(),
           {onConfig, onState, audioPlayStart, audioPlayEnd, audioPlayPush, onError, onConnected, onDisconnected});
}

void loop() {
  for (TouchEvent e = touchPoll(); e != TouchEvent::None; e = touchPoll()) onTouch(e);
  if (recording) {
    sendPendingAudio(SEND_CHUNK);
    peakDb = fmaxf(peakDb, audioLevelDb());
  }
  netLoop();
  if (announceDue && netReady() && !armed && !audioSpeaking() && !strcmp(serverState, "idle") &&
      millis() - wsUpMs > ANNOUNCE_DELAY_MS) {
    announceDue = false;
    showNow(Screen::Speaking, nullptr);
    audioPlayPcmBlocking(CONNECTED_PCM, CONNECTED_LEN);
  }
  if (!wifiEverUp) {
    if (netWifiUp()) wifiEverUp = true;
    else if (millis() > WIFI_SETUP_AFTER_MS) enterWifiSetup("30 s chua noi duoc WiFi");
  }
  batteryLoop();
  if (millis() - lastHealthLog >= HEALTH_LOG_EVERY_MS) {
    lastHealthLog = millis();
    Serial.printf("[RAM] heap %u (thap nhat %u), PSRAM %u | pin %.2f V %d%%\n", (unsigned)ESP.getFreeHeap(),
                  (unsigned)ESP.getMinFreeHeap(), (unsigned)ESP.getFreePsram(), batteryVolts(), batteryPercent());
  }
  updateScreen();
  displayLoop();
  delay(1);
}
