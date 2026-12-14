#pragma once

using SelfTestLog = void (*)(const char* line);

bool touchSelfTest(SelfTestLog log);
bool batterySelfTest(SelfTestLog log);
