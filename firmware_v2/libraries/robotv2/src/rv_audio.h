#pragma once
#include <Arduino.h>

enum class MicSource : uint8_t { Builtin = 0, Wireless = 1 };

constexpr float BUILTIN_GAIN = 1.0f;
constexpr float K35_GAIN = 8.0f;

bool audioBegin(size_t spkFifoBytes);
size_t audioSpkFifoBytes();

void audioSetMic(MicSource s);
MicSource audioMic();
void audioSetMicGain(MicSource s, float gain);
void audioSetMicSlot(MicSource s, uint8_t slot);
void audioCaptureStart();
void audioCaptureStop();
size_t audioAdpcmAvailable();
size_t audioReadAdpcm(uint8_t* dst, size_t max);
float audioLevelDb();
uint32_t audioLastClipMs();
uint32_t audioClipCount();
uint32_t audioDropCount();

void audioSetVolume(int pct);
void audioPlayStart();
void audioPlayPush(const uint8_t* adpcm, size_t len);
void audioPlayEnd();
bool audioSpeaking();
uint32_t audioSpeakEndMs();
void audioPlayPcmBlocking(const int16_t* pcm, size_t samples);
