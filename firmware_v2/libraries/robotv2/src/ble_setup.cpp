#include "ble_setup.h"
#include <BLE2902.h>
#include <BLEDevice.h>
#include <BLESecurity.h>
#include <BLEServer.h>
#include <WiFi.h>

namespace {
const char* SERVICE_UUID = "6f2a0001-8b5e-4c1e-9a43-2b7f4d1c0a00";
const char* INFO_UUID = "6f2a0002-8b5e-4c1e-9a43-2b7f4d1c0a00";
const char* NETWORKS_UUID = "6f2a0003-8b5e-4c1e-9a43-2b7f4d1c0a00";
const char* CONFIG_UUID = "6f2a0004-8b5e-4c1e-9a43-2b7f4d1c0a00";
const char* STATUS_UUID = "6f2a0005-8b5e-4c1e-9a43-2b7f4d1c0a00";
const char* COMMAND_UUID = "6f2a0006-8b5e-4c1e-9a43-2b7f4d1c0a00";
const uint32_t SETUP_MS = 5UL * 60UL * 1000UL;
const uint32_t TEST_MS = 15000;

BLECharacteristic* statusChr = nullptr;
BLECharacteristic* networksChr = nullptr;
portMUX_TYPE mux = portMUX_INITIALIZER_UNLOCKED;
char configBuf[512];
volatile size_t configLen = 0;
volatile bool configWaiting = false;
volatile bool scanWaiting = false;
BleStatusFn statusFn = nullptr;

void setStatus(const char* s) {
  statusChr->setValue(s);
  statusChr->notify();
  if (statusFn) statusFn(s);
  Serial.printf("[BLE] trang thai %s\n", s);
}

void scanNetworks() {
  setStatus("scanning");
  int n = WiFi.scanNetworks();
  std::vector<WifiNetwork> nets;
  for (int i = 0; i < n; i++) nets.push_back({WiFi.SSID(i), WiFi.RSSI(i), WiFi.encryptionType(i) == WIFI_AUTH_OPEN});
  WiFi.scanDelete();
  String json = networksJson(nets);
  networksChr->setValue(json);
  Serial.printf("[BLE] quet duoc %d mang, gui %u byte\n", n, (unsigned)json.length());
  setStatus("waiting");
}

const char* testConfig(const RobotConfig& c) {
  setStatus("testing");
  WiFi.begin(c.ssid.c_str(), c.pass.c_str());
  uint32_t t = millis();
  while (millis() - t < TEST_MS) {
    wl_status_t s = WiFi.status();
    if (s == WL_CONNECTED) return "ok";
    if (s == WL_NO_SSID_AVAIL) return "fail:no_ssid";
    if (s == WL_CONNECT_FAILED || s == WL_CONNECTION_LOST) return "fail:auth";
    delay(100);
  }
  return "fail:timeout";
}

class ServerCb : public BLEServerCallbacks {
  void onConnect(BLEServer*) override { Serial.println("[BLE] dien thoai da noi"); }
  void onDisconnect(BLEServer* s) override {
    Serial.println("[BLE] dien thoai da ngat");
    s->startAdvertising();
  }
};

class ConfigCb : public BLECharacteristicCallbacks {
  void onWrite(BLECharacteristic* c) override {
    String v = c->getValue();
    size_t n = v.length() < sizeof(configBuf) ? v.length() : sizeof(configBuf);
    portENTER_CRITICAL(&mux);
    memcpy(configBuf, v.c_str(), n);
    configLen = n;
    configWaiting = true;
    portEXIT_CRITICAL(&mux);
  }
};

class CommandCb : public BLECharacteristicCallbacks {
  void onWrite(BLECharacteristic* c) override {
    String v = c->getValue();
    v.trim();
    if (v == "scan") scanWaiting = true;
  }
};

void handleConfig() {
  char local[sizeof(configBuf)];
  size_t len;
  portENTER_CRITICAL(&mux);
  len = configLen;
  memcpy(local, configBuf, len);
  configWaiting = false;
  portEXIT_CRITICAL(&mux);
  RobotConfig c;
  ConfigResult r = parseConfig(local, len, c);
  if (r == ConfigResult::BadJson) {
    setStatus("fail:bad_json");
    return;
  }
  if (r == ConfigResult::BadValue) {
    setStatus("fail:bad_value");
    return;
  }
  const char* result = testConfig(c);
  if (!strcmp(result, "ok")) {
    saveConfig(c);
    setStatus("ok");
    delay(1000);
    ESP.restart();
  }
  WiFi.disconnect();
  setStatus(result);
}
}

String bleDeviceName(const char* robotId) {
  static const char PREFIX[] = "robot-";
  const size_t prefixLen = sizeof(PREFIX) - 1;
  return String("Robot-") + (strncmp(robotId, PREFIX, prefixLen) == 0 ? robotId + prefixLen : robotId);
}

void runBleSetup(const RobotConfig& current, const char* robotId, const char* fw, BleStatusFn onStatus) {
  statusFn = onStatus;
  Serial.println("[BLE] CHE DO CAI WIFI QUA BLUETOOTH (5 phut)");
  WiFi.mode(WIFI_STA);
  WiFi.disconnect();
  String name = bleDeviceName(robotId);
  BLEDevice::init(name.c_str());
  BLEDevice::setMTU(247);
  BLESecurity::setAuthenticationMode(true, false, true);
  BLESecurity::setCapability(ESP_IO_CAP_NONE);
  BLESecurity::setInitEncryptionKey(ESP_BLE_ENC_KEY_MASK | ESP_BLE_ID_KEY_MASK);
  BLESecurity::setRespEncryptionKey(ESP_BLE_ENC_KEY_MASK | ESP_BLE_ID_KEY_MASK);
  BLEServer* server = BLEDevice::createServer();
  server->setCallbacks(new ServerCb());
  BLEService* svc = server->createService(BLEUUID(SERVICE_UUID), 20);
  BLECharacteristic* info = svc->createCharacteristic(INFO_UUID, BLECharacteristic::PROPERTY_READ);
  info->setValue(infoJson(robotId, fw, current));
  networksChr = svc->createCharacteristic(NETWORKS_UUID, BLECharacteristic::PROPERTY_READ);
  networksChr->setValue("[]");
  BLECharacteristic* config =
      svc->createCharacteristic(CONFIG_UUID, BLECharacteristic::PROPERTY_WRITE | BLECharacteristic::PROPERTY_WRITE_ENC);
  config->setAccessPermissions(ESP_GATT_PERM_WRITE_ENCRYPTED);
  config->setCallbacks(new ConfigCb());
  statusChr = svc->createCharacteristic(STATUS_UUID, BLECharacteristic::PROPERTY_READ | BLECharacteristic::PROPERTY_NOTIFY);
  statusChr->addDescriptor(new BLE2902());
  statusChr->setValue("waiting");
  BLECharacteristic* command = svc->createCharacteristic(COMMAND_UUID, BLECharacteristic::PROPERTY_WRITE);
  command->setCallbacks(new CommandCb());
  svc->start();
  BLEAdvertising* adv = BLEDevice::getAdvertising();
  BLEAdvertisementData advData;
  advData.setFlags(0x06);
  advData.setCompleteServices(BLEUUID(SERVICE_UUID));
  BLEAdvertisementData scanData;
  scanData.setName(name);
  adv->setAdvertisementData(advData);
  adv->setScanResponseData(scanData);
  scanNetworks();
  adv->start();
  Serial.printf("[BLE] dang phat ten %s\n", name.c_str());
  uint32_t start = millis();
  while (millis() - start < SETUP_MS) {
    if (scanWaiting) {
      scanWaiting = false;
      scanNetworks();
    }
    if (configWaiting) handleConfig();
    delay(20);
  }
  Serial.println("[BLE] het 5 phut, khoi dong lai");
  ESP.restart();
}
