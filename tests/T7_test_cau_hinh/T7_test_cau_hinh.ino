#include <ArduinoJson.h>
#include "robot_config.h"

int passed = 0;
int failed = 0;

void check(bool ok, const char* name) {
  if (ok) passed++;
  else {
    failed++;
    Serial.printf("FAIL %s\n", name);
  }
}

ConfigResult parse(const char* json, RobotConfig& c) { return parseConfig(json, strlen(json), c); }

ConfigResult parse(const char* json) {
  RobotConfig c;
  return parse(json, c);
}

void setup() {
  Serial.begin(115200);
  delay(500);
  Serial.println("\n===== T7: TEST CAU HINH =====");

  RobotConfig c;
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"12345678\",\"host\":\"1.2.3.4\",\"port\":14445}", c) == ConfigResult::Ok &&
            c.ssid == "Nha" && c.pass == "12345678" && c.host == "1.2.3.4" && c.port == 14445,
        "parse ok");
  check(parse("{\"ssid\":\"Nhà Lan\",\"pass\":\"\",\"host\":\"h\",\"port\":1}") == ConfigResult::Ok, "open network, utf8");
  check(parse("{bad") == ConfigResult::BadJson, "bad json");
  check(parse("[1,2]") == ConfigResult::BadValue, "not an object");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"1234567\",\"host\":\"h\",\"port\":1}") == ConfigResult::BadValue, "pass 7");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"1234567890123456789012345678901234567890123456789012345678901234\",\"host\":\"h\",\"port\":1}") == ConfigResult::BadValue, "pass 64");
  check(parse("{\"ssid\":\"123456789012345678901234567890123\",\"pass\":\"\",\"host\":\"h\",\"port\":1}") == ConfigResult::BadValue, "ssid 33");
  check(parse("{\"ssid\":\"\",\"pass\":\"\",\"host\":\"h\",\"port\":1}") == ConfigResult::BadValue, "ssid empty");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"\",\"port\":1}") == ConfigResult::BadValue, "host empty");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"h\",\"port\":0}") == ConfigResult::BadValue, "port 0");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"h\",\"port\":70000}") == ConfigResult::BadValue, "port 70000");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"h\",\"port\":\"80\"}") == ConfigResult::BadValue, "port string");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"port\":1}") == ConfigResult::BadValue, "host missing");

  std::vector<WifiNetwork> nets = {{"A", -70, false}, {"B", -50, true}, {"A", -40, false}, {"", -30, false}};
  check(networksJson(nets) == "[{\"ssid\":\"A\",\"rssi\":-40,\"open\":false},{\"ssid\":\"B\",\"rssi\":-50,\"open\":true}]",
        "networks sorted dedup");
  check(networksJson({}) == "[]", "networks empty");
  std::vector<WifiNetwork> many;
  for (int i = 0; i < 40; i++) many.push_back({String("Mang-so-") + i + "-xxxxxxxxxxxxxxxxxxxxx", -40 - i, false});
  String big = networksJson(many);
  check(big.length() <= 500 && big.startsWith("[{") && big.endsWith("}]"), "networks fit 500");

  String s32(""), s63(""), s64("");
  for (int i = 0; i < 32; i++) s32 += 'a';
  for (int i = 0; i < 63; i++) s63 += 'b';
  s64 = s63 + "b";
  RobotConfig edge;
  check(parse((String("{\"ssid\":\"") + s32 + "\",\"pass\":\"\",\"host\":\"h\",\"port\":1}").c_str(), edge) == ConfigResult::Ok && edge.ssid == s32, "ssid 32");
  check(parse((String("{\"ssid\":\"Nha\",\"pass\":\"") + s63 + "\",\"host\":\"h\",\"port\":1}").c_str()) == ConfigResult::Ok, "pass 63");
  check(parse((String("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"") + s63 + "\",\"port\":1}").c_str()) == ConfigResult::Ok, "host 63");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"h\",\"port\":65535}") == ConfigResult::Ok, "port 65535");
  check(parse((String("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"") + s64 + "\",\"port\":1}").c_str()) == ConfigResult::BadValue, "host 64");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"h\",\"port\":65536}") == ConfigResult::BadValue, "port 65536");
  check(parse("{\"ssid\":\"Nha\",\"host\":\"h\",\"port\":1}") == ConfigResult::BadValue, "pass missing");
  check(parse("{\"ssid\":null,\"pass\":\"\",\"host\":\"h\",\"port\":1}") == ConfigResult::BadValue, "ssid null");
  check(parse("{\"ssid\":\"Nha\",\"pass\":\"\",\"host\":\"h\",\"port\":80.5}") == ConfigResult::BadValue, "port 80.5");

  JsonDocument bigDoc;
  bool bigOk = !deserializeJson(bigDoc, big) && bigDoc.as<JsonArray>().size() >= 5;
  bool ordered = bigOk;
  int32_t prev = 0;
  bool first = true;
  if (bigOk) {
    for (JsonObject o : bigDoc.as<JsonArray>()) {
      int32_t r = o["rssi"].as<int32_t>();
      if (!first && r > prev) ordered = false;
      prev = r;
      first = false;
    }
  }
  check(bigOk && ordered && String(bigDoc[0]["ssid"].as<const char*>()) == "Mang-so-0-xxxxxxxxxxxxxxxxxxxxx", "networks parse back sorted");

  RobotConfig info;
  info.ssid = "Nha";
  info.pass = "bimat123";
  info.host = "1.2.3.4";
  info.port = 14445;
  check(infoJson("robot-01", "t5-api-5", info) == "{\"id\":\"robot-01\",\"fw\":\"t5-api-5\",\"ssid\":\"Nha\",\"host\":\"1.2.3.4\",\"port\":14445}",
        "info json without password");

  RobotConfig defaults;
  defaults.ssid = "Mac dinh";
  defaults.pass = "12345678";
  defaults.host = "15.235.204.230";
  defaults.port = 14445;
  clearConfig("robottest");
  RobotConfig loaded = loadConfig(defaults, "robottest");
  check(loaded.ssid == "Mac dinh" && loaded.port == 14445, "defaults when empty");
  saveConfig(info, "robottest");
  loaded = loadConfig(defaults, "robottest");
  check(loaded.ssid == "Nha" && loaded.pass == "bimat123" && loaded.host == "1.2.3.4" && loaded.port == 14445, "save load");
  RobotConfig openNet = info;
  openNet.pass = "";
  saveConfig(openNet, "robottest");
  loaded = loadConfig(defaults, "robottest");
  check(loaded.ssid == "Nha" && loaded.pass == "", "open network round trip");
  RobotConfig none = loadConfig(defaults, "robotnone");
  check(none.ssid == defaults.ssid && none.pass == defaults.pass && none.host == defaults.host && none.port == defaults.port, "missing namespace");
  check(!takeSetupFlag("robottest"), "no flag");
  setSetupFlag("robottest");
  check(takeSetupFlag("robottest"), "flag set");
  check(!takeSetupFlag("robottest"), "flag cleared");
  clearConfig("robottest");

  Serial.printf("KET QUA: %d PASS, %d FAIL\n", passed, failed);
}

void loop() { delay(1000); }
