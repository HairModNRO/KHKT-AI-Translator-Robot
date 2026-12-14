#include <rv_audio.h>
#include <rv_testkit.h>

static const float GAINS[] = {BUILTIN_GAIN};

void setup() {
  Serial.begin(115200);
  delay(500);
  if (!audioBegin(64 * 1024)) testHalt("T5 LOI: khoi dong am thanh (xem dong [AUDIO] o tren)");
  audioSetMic(MicSource::Builtin);
  audioCaptureStart();
  Serial.println("T5 mic may: lam theo dong === (5 giay IM LANG, 5 giay NOI), 10 giay kenh trai roi 10 giay kenh phai");
  Serial.println("Dat (kenh trai): IM LANG dinh < -60 dBFS; NOI dinh -30..-15 dBFS; tran 0; rot 0");
}

void loop() { micMeterStep(MicSource::Builtin, GAINS, 1); }
