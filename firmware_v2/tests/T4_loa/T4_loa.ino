#include <connected_vi.h>
#include <rv_audio.h>
#include <rv_pins.h>
#include <rv_testkit.h>
#include <rv_touch.h>

static int volume = 60;

static void play(int v) {
  volume = constrain(v, 0, 100);
  audioSetVolume(volume);
  Serial.printf("T4: am luong %d%%\n", volume);
  audioPlayPcmBlocking(CONNECTED_PCM, CONNECTED_LEN);
}

void setup() {
  Serial.begin(115200);
  delay(500);
  if (!audioBegin(64 * 1024)) testHalt("T4 LOI: khoi dong am thanh (xem dong [AUDIO] o tren)");
  touchBegin(PIN_TOUCH);
  Serial.println("T4: gui so 0-100 -> doc 'Da ket noi' o muc do; '?' -> hoi am luong; dong trong hoac cham nut -> doc lai");
}

void loop() {
  if (Serial.available()) {
    String cmd = Serial.readStringUntil('\n');
    cmd.trim();
    if (cmd == "?") Serial.printf("T4: am luong hien tai %d%%\n", volume);
    else play(cmd.length() ? cmd.toInt() : volume);
  }
  TouchEvent e = touchPoll();
  if (e == TouchEvent::Hint || e == TouchEvent::TalkEnd) play(volume);
}
