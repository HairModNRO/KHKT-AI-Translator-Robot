#include <rv_audio.h>
#include <rv_display.h>
#include <rv_dsp.h>
#include <rv_pins.h>
#include <rv_testkit.h>
#include <rv_touch.h>

static const uint32_t MAX_REC_MS = 3000;
static const size_t MAX_BYTES = DSP_FS * MAX_REC_MS / 1000 / 2;
static uint8_t* rec = nullptr;
static uint8_t sink[512];
static size_t recLen = 0;
static bool recording = false, duplexCheck = false;
static uint32_t talkStartMs = 0, duplexBytes = 0;
static float peakDb = -120, duplexPeakDb = -120;

static uint32_t adpcmMs(size_t bytes) { return bytes * 2 * 1000 / DSP_FS; }
static bool wireless() { return audioMic() == MicSource::Wireless; }
static void showStatus() { displaySetStatus({-127, "T7", wireless(), -1, false}); }

static void stopAndPlay() {
  audioCaptureStop();
  recording = false;
  Serial.printf("T7: giu %u ms, ghi %u ms, dinh %.1f dBFS, tran %u, rot %u, mic %s\n",
                (unsigned)(millis() - talkStartMs + TouchLogic::HOLD_MS), (unsigned)adpcmMs(recLen), peakDb, audioClipCount(),
                audioDropCount(), wireless() ? "K35" : "may");
  audioPlayStart();
  audioPlayPush(rec, recLen);
  audioPlayEnd();
  duplexCheck = wireless();
  if (duplexCheck) {
    duplexBytes = 0;
    duplexPeakDb = -120;
    audioCaptureStart();
  }
}

static void finishDuplexCheck() {
  audioCaptureStop();
  duplexCheck = false;
  bool ok = duplexBytes * 5 >= recLen * 4;
  Serial.printf("T7 song cong: trong luc loa phat %u ms, K35 thu duoc %u ms, dinh %.1f dBFS -> %s\n", (unsigned)adpcmMs(recLen),
                (unsigned)adpcmMs(duplexBytes), duplexPeakDb, ok ? "DAT" : "LOI");
}

void setup() {
  Serial.begin(115200);
  delay(500);
  displayBegin();
  touchBegin(PIN_TOUCH);
  rec = (uint8_t*)ps_malloc(MAX_BYTES);
  if (!rec) testHalt("T7 LOI: khong cap duoc PSRAM cho ban ghi");
  if (!audioBegin(256 * 1024)) {
    displaySetScreen(Screen::Boot, "LỖI khởi động âm thanh");
    displayLoop();
    testHalt("T7 LOI: khoi dong am thanh (xem dong [AUDIO] o tren)");
  }
  showStatus();
  Serial.println("T7: giu nut de ghi (toi da 3 giay), tha ra de nghe lai; cham nhanh 2 lan de doi mic");
  Serial.printf("Dat: ghi ~ giu - %u ms (+-15%%); nghe lai ro, khong vap/re; mic K35: dinh > -50 dBFS khi noi, dong 'song cong' DAT\n",
                (unsigned)TouchLogic::HOLD_MS);
}

void loop() {
  switch (touchPoll()) {
    case TouchEvent::TalkStart:
      if (audioSpeaking() || duplexCheck) {
        Serial.println("T7: dang phat lai, cho xong roi giu nut");
        break;
      }
      recLen = 0;
      peakDb = -120;
      talkStartMs = millis();
      audioCaptureStart();
      recording = true;
      break;
    case TouchEvent::TalkEnd:
      if (recording) stopAndPlay();
      break;
    case TouchEvent::SwitchMic: {
      MicSource m = wireless() ? MicSource::Builtin : MicSource::Wireless;
      audioSetMic(m);
      showStatus();
      displayToast(m == MicSource::Wireless ? "Đã chuyển: Mic cài áo" : "Đã chuyển: Mic máy");
      break;
    }
    default:
      break;
  }
  if (recording) {
    recLen += audioReadAdpcm(rec + recLen, MAX_BYTES - recLen);
    peakDb = fmaxf(peakDb, audioLevelDb());
    displaySetLevel(audioLevelDb(), adpcmMs(recLen));
    if (recLen >= MAX_BYTES) stopAndPlay();
  }
  if (duplexCheck) {
    while (size_t n = audioReadAdpcm(sink, sizeof(sink))) duplexBytes += n;
    duplexPeakDb = fmaxf(duplexPeakDb, audioLevelDb());
    if (!audioSpeaking()) finishDuplexCheck();
  }
  if (recording) displaySetScreen(Screen::Listening);
  else if (audioSpeaking()) displaySetScreen(Screen::Speaking);
  else displaySetScreen(Screen::Ready, "Giữ nút để ghi 3 giây");
  displayLoop();
}
