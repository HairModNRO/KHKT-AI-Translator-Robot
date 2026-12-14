#pragma once
#include <Arduino.h>
#include <ArduinoJson.h>
#include <Preferences.h>
#include <algorithm>
#include <vector>

struct RobotConfig {
  String ssid;
  String pass;
  String host;
  uint16_t port = 0;
};

struct WifiNetwork {
  String ssid;
  int32_t rssi;
  bool open;
};

enum class ConfigResult { Ok, BadJson, BadValue };

inline bool configValid(const RobotConfig& c) {
  size_t pass = c.pass.length();
  return c.ssid.length() >= 1 && c.ssid.length() <= 32 && (pass == 0 || (pass >= 8 && pass <= 63)) &&
         c.host.length() >= 1 && c.host.length() <= 63 && c.port >= 1;
}

inline ConfigResult parseConfig(const char* json, size_t len, RobotConfig& out) {
  JsonDocument doc;
  if (deserializeJson(doc, json, len)) return ConfigResult::BadJson;
  if (!doc["ssid"].is<const char*>() || !doc["pass"].is<const char*>() || !doc["host"].is<const char*>() ||
      !doc["port"].is<long>())
    return ConfigResult::BadValue;
  long port = doc["port"].as<long>();
  if (port < 1 || port > 65535) return ConfigResult::BadValue;
  RobotConfig c;
  c.ssid = doc["ssid"].as<const char*>();
  c.pass = doc["pass"].as<const char*>();
  c.host = doc["host"].as<const char*>();
  c.port = static_cast<uint16_t>(port);
  if (!configValid(c)) return ConfigResult::BadValue;
  out = c;
  return ConfigResult::Ok;
}

inline String infoJson(const char* id, const char* fw, const RobotConfig& c) {
  JsonDocument doc;
  doc["id"] = id;
  doc["fw"] = fw;
  doc["ssid"] = c.ssid;
  doc["host"] = c.host;
  doc["port"] = c.port;
  String out;
  serializeJson(doc, out);
  return out;
}

inline String networksJson(std::vector<WifiNetwork> nets, size_t maxBytes = 500) {
  std::sort(nets.begin(), nets.end(), [](const WifiNetwork& a, const WifiNetwork& b) { return a.rssi > b.rssi; });
  std::vector<String> seen;
  String out = "[";
  for (const auto& n : nets) {
    if (n.ssid.length() == 0) continue;
    if (std::find(seen.begin(), seen.end(), n.ssid) != seen.end()) continue;
    JsonDocument doc;
    doc["ssid"] = n.ssid;
    doc["rssi"] = n.rssi;
    doc["open"] = n.open;
    String item;
    serializeJson(doc, item);
    size_t extra = item.length() + (seen.empty() ? 0 : 1);
    if (out.length() + extra + 1 > maxBytes) break;
    if (!seen.empty()) out += ',';
    out += item;
    seen.push_back(n.ssid);
  }
  out += ']';
  return out;
}

inline RobotConfig loadConfig(const RobotConfig& defaults, const char* ns = "robot") {
  RobotConfig c = defaults;
  Preferences p;
  if (!p.begin(ns, true)) return c;
  if (p.isKey("ssid")) {
    c.ssid = p.getString("ssid", defaults.ssid);
    c.pass = p.getString("pass", defaults.pass);
    c.host = p.getString("host", defaults.host);
    c.port = p.getUShort("port", defaults.port);
  }
  p.end();
  return c;
}

inline void saveConfig(const RobotConfig& c, const char* ns = "robot") {
  Preferences p;
  p.begin(ns, false);
  p.putString("ssid", c.ssid);
  p.putString("pass", c.pass);
  p.putString("host", c.host);
  p.putUShort("port", c.port);
  p.end();
}

inline void setSetupFlag(const char* ns = "robot") {
  Preferences p;
  p.begin(ns, false);
  p.putBool("setup", true);
  p.end();
}

inline bool takeSetupFlag(const char* ns = "robot") {
  Preferences p;
  if (!p.begin(ns, false)) return false;
  bool flag = p.getBool("setup", false);
  if (flag) p.remove("setup");
  p.end();
  return flag;
}

inline void clearConfig(const char* ns) {
  Preferences p;
  p.begin(ns, false);
  p.clear();
  p.end();
}
