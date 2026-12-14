#pragma once
#include <Arduino.h>
#include "robot_config.h"

enum class NetLink : uint8_t { NoWifi, Connecting, Vps, Phone };

struct NetHandlers {
  void (*onConfig)(int volume);
  void (*onState)(const char* state);
  void (*onTtsStart)();
  void (*onTtsEnd)();
  void (*onAudio)(const uint8_t* data, size_t len);
  void (*onError)(const char* msg);
  void (*onConnected)();
  void (*onDisconnected)();
};

void netBegin(const RobotConfig& cfg, const char* robotId, const char* robotKey, const char* fw, size_t spkBufBytes,
              const NetHandlers& handlers);
void netLoop();
NetLink netLink();
bool netWifiUp();
bool netReady();
bool netUsingPhone();
int netRssi();
void netSendStart();
void netSendEnd();
void netSendAudio(const uint8_t* data, size_t len);
