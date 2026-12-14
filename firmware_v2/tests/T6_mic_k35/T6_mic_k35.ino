#include <rv_audio.h>
#include <rv_testkit.h>

static const float GAINS[] = {1.0f, 8.0f, 16.0f};

void setup() {
  Serial.begin(115200);
  delay(500);
  if (!audioBegin(64 * 1024)) testHalt("T6 LOI: khoi dong am thanh (xem dong [AUDIO] o tren)");
  audioSetMic(MicSource::Wireless);
  audioCaptureStart();
  Serial.println("T6 mic K35: bat bo phat, cam bo thu vao jack; lam theo dong === (5 giay IM LANG, 5 giay NOI)");
  Serial.println("Thu lan luot he so 1/8/16 o kenh trai roi kenh phai (60 giay mot vong)");
  Serial.println("Chon kenh co tieng + he so cho NOI dinh -30..-15 dBFS, IM LANG dinh < -55 dBFS, tran 0");
}

void loop() { micMeterStep(MicSource::Wireless, GAINS, sizeof(GAINS) / sizeof(GAINS[0])); }
