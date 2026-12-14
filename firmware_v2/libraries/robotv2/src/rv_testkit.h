#pragma once
#include <Arduino.h>
#include "rv_audio.h"

[[noreturn]] void testHalt(const char* why);
void testLog(const char* line);
void micMeterStep(MicSource src, const float* gains, int gainCount);
