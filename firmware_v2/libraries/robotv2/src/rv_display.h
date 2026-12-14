#pragma once
#include <Arduino.h>

#ifndef RV_LCD_ILI9341
#define RV_LCD_ILI9341 0
#endif
#ifndef RV_LCD_INVERT
#define RV_LCD_INVERT 1
#endif
#ifndef RV_LCD_BGR
#define RV_LCD_BGR 0
#endif

enum class Screen : uint8_t { Boot, WifiJoin, Reconnect, Ready, Listening, Translating, Speaking, BleSetup };

struct StatusInfo {
  int rssi;
  const char* link;
  bool wireless;
  int battery;
  bool lowBattery;
};

void displayBegin();
void displaySetScreen(Screen s, const char* sub = nullptr);
void displaySetStatus(const StatusInfo& s);
void displaySetLevel(float db, uint32_t elapsedMs);
void displayToast(const char* text, uint32_t ms = 2000);
void displayLoop();
void displayTestPattern(const char* label);
