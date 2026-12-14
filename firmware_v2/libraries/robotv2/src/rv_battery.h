#pragma once

int batteryPercentFor(float volts);
void batteryBegin(int pin);
void batteryLoop();
float batteryVolts();
int batteryPercent();
bool batteryPresent();
bool batteryLow();
