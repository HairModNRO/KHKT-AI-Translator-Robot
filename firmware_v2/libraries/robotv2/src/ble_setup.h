#pragma once
#include "robot_config.h"

using BleStatusFn = void (*)(const char* status);

String bleDeviceName(const char* robotId);
void runBleSetup(const RobotConfig& current, const char* robotId, const char* fw, BleStatusFn onStatus);
