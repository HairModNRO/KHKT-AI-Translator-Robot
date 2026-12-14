#pragma once
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#define HIGH 1
#define LOW 0
#define INPUT 0
inline uint32_t millis() { return 0; }
inline int digitalRead(int) { return 0; }
inline void pinMode(int, int) {}
inline uint32_t analogReadMilliVolts(int) { return 0; }
